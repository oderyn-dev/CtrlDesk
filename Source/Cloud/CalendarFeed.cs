using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;
using Ical.Net.Evaluation;

namespace CtrlDesk
{
    internal static class CalendarLibraries
    {
        private static readonly object gate = new object();
        private static bool ready;
        internal static void Load()
        {
            lock(gate)
            {
                if(ready)return;
                AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender,ResolveEventArgs e)
                {
                    var name=new AssemblyName(e.Name).Name;
                    using(var input=typeof(CalendarLibraries).Assembly.GetManifestResourceStream("CtrlDesk.Library."+name+".dll"))
                    {
                        if(input==null)return null;
                        using(var buffer=new MemoryStream()){input.CopyTo(buffer);return Assembly.Load(buffer.ToArray());}
                    }
                };
                ready=true;
            }
        }
    }

    internal static class ICalendarReader
    {
        private static DateTime Local(CalDateTime d)
        { return !d.HasTime || d.IsFloating ? DateTime.SpecifyKind(d.Value,DateTimeKind.Unspecified) : d.AsUtc.ToLocalTime(); }

        private static string Id(string source, string uid, string occurrence)
        {
            using(var sha=SHA256.Create())return "ics-"+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(source+"\n"+uid+"\n"+occurrence))).Replace("-","");
        }

        internal static CalendarEntry[] Read(string text,string source,DateTime anchor)
        {
            CalendarLibraries.Load();
            if(String.IsNullOrWhiteSpace(text)||text.IndexOf("BEGIN:VCALENDAR",StringComparison.OrdinalIgnoreCase)<0)
                throw new PlannerInputException("VCALENDAR 형식의 ICS 파일을 선택하세요.");
            return Parse(text,source,anchor);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static CalendarEntry[] Parse(string text,string source,DateTime anchor)
        {
            var calendar=Ical.Net.Calendar.Load(text);
            if(calendar==null)throw new PlannerInputException("ICS 달력을 읽지 못했습니다.");
            var sourceKey = source == "file" ? null : CalendarSource.KeyFor("ics", source);
            var sourceName = CloudText.Label(calendar.Properties.Get<string>("X-WR-CALNAME"), "ICS 구독");
            var from=anchor.Date.AddYears(-1);
            var until=anchor.Date.AddYears(2);
            var result=new Dictionary<string,CalendarEntry>();
            var privateSeries = new HashSet<string>(calendar.Events.Where(e => e.RecurrenceIdentifier == null && Private(e)).Select(e => e.Uid));
            foreach(var item in calendar.Events.Where(e=>e.RecurrenceIdentifier==null && e.RecurrenceRule==null && !e.Properties.ContainsKey("RDATE")))
            {
                if(item.DtStart==null)continue;
                Add(result,item,item.DtStart,item.DtEnd??item.DtStart.Add(item.EffectiveDuration),source,sourceKey,sourceName,false, Private(item));
            }
            var series=calendar.Events.Where(e=>e.RecurrenceRule!=null||e.Properties.ContainsKey("RDATE")||e.RecurrenceIdentifier!=null).Select(e=>e.Uid).ToArray();
            if(series.Length>0)
            {
                var ids=new HashSet<string>(series);
                var options=new EvaluationOptions{MaxUnmatchedIncrementsLimit=1000};
                foreach(var occurrence in calendar.GetOccurrences<CalendarEvent>(new CalDateTime(DateTime.SpecifyKind(from,DateTimeKind.Unspecified)),options))
                {
                    var start=occurrence.Period.StartTime;
                    if(Local(start)>=until)break;
                    var item=occurrence.Source as CalendarEvent;
                    if(item!=null && ids.Contains(item.Uid))Add(result,item,start,occurrence.Period.EffectiveEndTime,source,sourceKey,sourceName,true, Private(item) || privateSeries.Contains(item.Uid));
                }
            }
            return result.Values.OrderBy(e=>e.Start).ToArray();
        }

        private static bool Private(CalendarEvent item)
        { return String.Equals(item.Class,"PRIVATE",StringComparison.OrdinalIgnoreCase) || String.Equals(item.Class,"CONFIDENTIAL",StringComparison.OrdinalIgnoreCase); }

        private static void Add(Dictionary<string,CalendarEntry> set,CalendarEvent item,CalDateTime date,CalDateTime stop,string source,string sourceKey,string sourceName,bool recurring,bool isPrivate)
        {
            if(String.Equals(item.Status,"CANCELLED",StringComparison.OrdinalIgnoreCase) || String.IsNullOrWhiteSpace(item.Uid))return;
            var start=Local(date);
            var end=stop==null?(date.HasTime?start:start.AddDays(1)):Local(stop);
            if(end<start || start.Year<1900 || end.Year>9997)return;
            var identity=item.RecurrenceIdentifier==null?date:item.RecurrenceIdentifier.StartTime;
            string key=Id(source,item.Uid,recurring?identity.Value.ToString("s",CultureInfo.InvariantCulture):"");
            if(set.Count>=10000&&!set.ContainsKey(key))throw new PlannerInputException("ICS 일정이 10,000개를 넘습니다. 기간을 줄인 달력을 사용하세요.");
            var title=String.IsNullOrWhiteSpace(item.Summary)?"제목 없는 일정":item.Summary;
            set[key]=new CalendarEntry { Id=key,Title=title,Start=start,End=end,AllDay=!date.HasTime,Calendar=sourceName,
                SubscriptionKey=sourceKey,SourcePrivate=isPrivate,
                StartUtc=date.HasTime && !date.IsFloating ? (DateTime?)date.AsUtc : null,
                EndUtc=stop!=null && stop.HasTime && !stop.IsFloating ? (DateTime?)stop.AsUtc : null,
                Location=item.Location,Description=item.Description,Category=WorkClassification.ForTitle(title,WorkCategory.Automatic),
                Activity=WorkClassification.ActivityFor(title,DesignActivity.Automatic), ShowAsFree=String.Equals(item.Transparency,"TRANSPARENT",StringComparison.OrdinalIgnoreCase) };
        }
    }

    public sealed class CalendarFeedCache { public string Url {get;set;} public string Text {get;set;} public string CheckedUtc {get;set;} }

    internal sealed class CalendarFeed
    {
        private const int Limit=3*1024*1024;
        private readonly HttpClient http;
        private readonly string cachePath;
        private CalendarFeedCache cache = new CalendarFeedCache();
        private int generation;
        private DateTime anchor=DateTime.Today;
        private DateTime? entriesAnchor;
        private bool unreadableCache;

        internal bool HasRange(DateTime first, DateTime until)
        {
            if (unreadableCache) return false;
            return !Configured || (entriesAnchor.HasValue && first >= entriesAnchor.Value.AddYears(-1) &&
                until <= entriesAnchor.Value.AddYears(2));
        }
        internal CalendarEntry[] Entries {get;private set;}
        internal string Status {get;private set;}
        internal bool Configured {get{return !String.IsNullOrEmpty(cache.Url);}}
        internal CalendarSource Source { get { return !Configured ? null : new CalendarSource(CalendarSource.KeyFor("ics", cache.Url),
            Entries.Length == 0 ? "ICS 구독" : Entries[0].Calendar, "ICS"); } }
        internal event Action Changed;

        internal CalendarFeed(HttpClient client,string path)
        {
            http=client;
            cachePath=path;
            Entries=new CalendarEntry[0];
            Status="구독 없음";
            try
            {
                if(!File.Exists(path))return;
                var encoded=CloudJson.Read<string>(File.ReadAllText(path));
                var bytes=ProtectedData.Unprotect(Convert.FromBase64String(encoded),null,DataProtectionScope.CurrentUser);
                cache=CloudJson.Read<CalendarFeedCache>(Encoding.UTF8.GetString(bytes))??cache;
                if(Configured){Entries=ICalendarReader.Read(cache.Text,cache.Url,anchor);entriesAnchor=anchor;Status=Stamp(cache)+" · 저장본";}
            }catch(Exception){unreadableCache=true;
            Status="저장된 ICS 구독을 열 수 없습니다.";}
        }

        private static string Stamp(CalendarFeedCache state)
        {
            DateTime t;
            return DateTime.TryParse(state.CheckedUtc,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out t)?
                t.ToLocalTime().ToString("yyyy.MM.dd HH:mm")+" 갱신":"갱신 시각 미확인";
        }

        internal async Task SetMonth(DateTime day)
        {
            if(anchor.Year==day.Year && anchor.Month==day.Month)return;
            anchor=day.Date;
            if(!Configured)return;
            var data=cache;
            var requested=anchor;
            try {
                var next=await Task.Run(()=>ICalendarReader.Read(data.Text,data.Url,requested));
                if(cache!=data||anchor!=requested)return;
                Entries=next;
                entriesAnchor=requested;
                unreadableCache=false;
                if(Changed!=null)Changed();
            } catch(Exception){if(cache==data)Status="이 기간의 ICS 반복 일정을 펼칠 수 없습니다.";}
        }

        internal async Task<bool> Refresh(string address=null)
        {
            bool replacing=address!=null;
            var url=replacing?address.Trim():cache.Url;
            if(String.IsNullOrEmpty(url))return false;
            Uri uri;
            if(url.StartsWith("webcal://",StringComparison.OrdinalIgnoreCase))url="https://"+url.Substring(9);
            if(!Uri.TryCreate(url,UriKind.Absolute,out uri)||uri.Scheme!=Uri.UriSchemeHttps||uri.UserInfo.Length>0)
                throw new PlannerInputException("https 또는 webcal 구독 주소를 입력하세요.");
            var ticket=++generation;
            try
            {
                using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(35)))
                using(var reply=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,timeout.Token))
                {
                    reply.EnsureSuccessStatusCode();
                    if(reply.Content.Headers.ContentLength>Limit)throw new PlannerInputException("3 MB 이하의 ICS 달력을 사용하세요.");
                    using(var stream=await reply.Content.ReadAsStreamAsync())
                    using(var body=new MemoryStream())
                    {
                        var buffer=new byte[16384];
                        int count;
                        while((count=await stream.ReadAsync(buffer,0,buffer.Length,timeout.Token))>0)
                        {if(body.Length+count>Limit)throw new PlannerInputException("ICS 파일이 3 MB를 넘습니다.");body.Write(buffer,0,count);}
                        var raw=Encoding.UTF8.GetString(body.ToArray());
                        var date=anchor;
                        var next=await Task.Run(()=>ICalendarReader.Read(raw,url,date));
                        if(ticket!=generation)return false;
                        while(date!=anchor){date=anchor;next=await Task.Run(()=>ICalendarReader.Read(raw,url,date));if(ticket!=generation)return false;}
                        var saved=new CalendarFeedCache{Url=url,Text=raw,CheckedUtc=DateTime.UtcNow.ToString("o")};
                        var bytes=ProtectedData.Protect(Encoding.UTF8.GetBytes(CloudJson.Write(saved)),null,DataProtectionScope.CurrentUser);
                        LocalFile.Write(cachePath,Convert.ToBase64String(bytes));
                        cache=saved;
                        Entries=next;
                        entriesAnchor=date;
                        unreadableCache=false;
                        Status=Stamp(saved);
                        if(Changed!=null)Changed();
                        return true;
                    }
                }
            }
            catch(Exception e)
            {
                if(ticket==generation)Status=(e is PlannerInputException?e.Message:"ICS 갱신 실패")+(Configured?" · "+Stamp(cache)+" 저장본":"");
                return false;
            }
        }

        internal void Stop(){generation++;}

        internal void Remove()
        {
            if(File.Exists(cachePath))File.Delete(cachePath);
            generation++;
            cache=new CalendarFeedCache();
            entriesAnchor=null;
            unreadableCache=false;
            Entries=new CalendarEntry[0];
            Status="구독 없음";
            if(Changed!=null)Changed();
        }
    }

    internal sealed partial class PlannerStore
    {
        internal int ImportCalendar(CalendarEntry[] entries)
        {
            var ids=new HashSet<string>(document.Appointments.Select(a=>a.Id));
            var added=new List<PlannerAppointment>();
            foreach(var e in entries)
            {
                if(!ids.Add(e.Id))continue;
                var end=e.AllDay && e.End>e.Start?e.End.AddTicks(-1):e.End;
                var a=new PlannerAppointment {Id=e.Id,Title=e.Title,Day=DayKey(e.Start),EndDay=end.Date>e.Start.Date?DayKey(end):null,
                    StartsAt=e.AllDay?null:e.Start.ToString("HH:mm"),EndsAt=e.AllDay?null:e.End.ToString("HH:mm"),Place=e.Location,Notes=e.Description,
                    Category=e.Category,Activity=e.Activity,SourcePrivate=e.SourcePrivate,ShowAsFree=e.ShowAsFree};
                ValidateAppointment(a);
                added.Add(a);
            }
            var privateIds = new HashSet<string>(entries.Where(e => e.SourcePrivate).Select(e => e.Id));
            var updated = document.Appointments.Select(a => {
                if (a.SourcePrivate || !privateIds.Contains(a.Id)) return a;
                var copy = a.Copy(); copy.SourcePrivate = true; return copy;
            }).ToArray();
            if (added.Count > 0 || !updated.SequenceEqual(document.Appointments))
                Commit(new PlannerDocument { Appointments=updated.Concat(added).ToArray(), Tasks=document.Tasks });
            return added.Count;
        }
    }
}
