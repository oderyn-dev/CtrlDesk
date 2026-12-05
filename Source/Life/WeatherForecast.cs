using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace CtrlDesk
{
    internal sealed class WeatherHour
    {
        public long At {get;set;}
        public decimal? Celsius {get;set;}
        public decimal? RainMm {get;set;}
    }
    internal sealed class CityForecast
    {
        public string City {get;set;}
        public long Issued {get;set;}
        public long NextCheck {get;set;}
        public string Modified {get;set;}
        public WeatherHour[] Hours {get;set;}
        internal WeatherHour Now(long now)
        {return (Hours??new WeatherHour[0]).LastOrDefault(h=>h.At<=now && now-h.At<3600);}
        internal string Rain(WeatherCity city,long now)
        {
            var first=now-now%3600;
            var hours=(Hours??new WeatherHour[0]).Where(h=>h.At>=first && h.At<first+21600).ToArray();
            var wet=hours.FirstOrDefault(h=>h.RainMm>0);
            if(wet!=null) return city.Local(DateTimeOffset.FromUnixTimeSeconds(wet.At)).ToString("HH:mm")+"–"+
                city.Local(DateTimeOffset.FromUnixTimeSeconds(wet.At+3600)).ToString("HH:mm")+"  "+wet.RainMm.Value.ToString("0.##",CultureInfo.InvariantCulture)+" mm";
            return hours.Count(h=>h.RainMm.HasValue)==6?"앞으로 6시간 강수 예보 없음":"시간별 강수 자료 부족";
        }
    }
    internal sealed class WeatherForecasts : IDisposable
    {
        private sealed class WeatherData {public decimal? air_temperature {get;set;} public decimal? precipitation_amount {get;set;}}
        private sealed class Period {public WeatherData details {get;set;}}
        private sealed class WeatherPeriods {public Period instant {get;set;} public Period next_1_hours {get;set;}}
        private sealed class Point {public string time {get;set;} public WeatherPeriods data {get;set;}}
        private sealed class Metadata {public string updated_at {get;set;}}
        private sealed class Properties {public Metadata meta {get;set;} public Point[] timeseries {get;set;}}
        private sealed class ForecastResponse {public Properties properties {get;set;}}
        private readonly HttpClient client;
        private readonly string directory;
        private readonly Dictionary<string,CityForecast> cached=new Dictionary<string,CityForecast>();
        private readonly Dictionary<string,Task<CityForecast>> pending=new Dictionary<string,Task<CityForecast>>();
        private readonly Dictionary<string,long> retry=new Dictionary<string,long>();
        private readonly CancellationTokenSource life=new CancellationTokenSource();
        internal WeatherForecasts(string directory,HttpMessageHandler handler=null)
        {
            this.directory=directory;
            client=new HttpClient(handler??new HttpClientHandler {AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate});
            client.DefaultRequestHeaders.UserAgent.ParseAdd("CtrlDesk/1.8 (+https://github.com/oderyn-dev/CtrlDesk)");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            client.Timeout=TimeSpan.FromSeconds(16);
            client.MaxResponseContentBufferSize=2*1024*1024;
        }
        private string FileFor(WeatherCity city){return Path.Combine(directory,city.Id+".json");}
        internal CityForecast Cached(WeatherCity city)
        {
            CityForecast value;
            if(cached.TryGetValue(city.Id,out value))return value;
            try
            {
                if(File.Exists(FileFor(city)))value=CloudJson.Read<CityForecast>(File.ReadAllText(FileFor(city)));
                if(value!=null && (value.City!=city.Id || value.Hours==null || value.Hours.Any(h=>h==null)))value=null;
            }
            catch(Exception e){if(!(e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException))throw;value=null;}
            cached[city.Id]=value;
            return value;
        }
        internal Task<CityForecast> Get(WeatherCity city,DateTimeOffset now)
        {
            var old=Cached(city);
            long next;
            if(old!=null && old.NextCheck>now.ToUnixTimeSeconds())return Task.FromResult(old);
            if(retry.TryGetValue(city.Id,out next)&&next>now.ToUnixTimeSeconds())
                return old!=null?Task.FromResult(old):Task.FromException<CityForecast>(new IOException("날씨 조회 재시도 대기"));
            Task<CityForecast> active;
            if(pending.TryGetValue(city.Id,out active))return active;
            active=Fetch(city,old,now,life.Token);
            pending[city.Id]=active;
            return Finish(city.Id,active);
        }
        private async Task<CityForecast> Finish(string id,Task<CityForecast> request)
        {try{return await request;}finally{pending.Remove(id);}}
        private async Task<CityForecast> Fetch(WeatherCity city,CityForecast old,DateTimeOffset now,CancellationToken token)
        {
            var url=String.Format(CultureInfo.InvariantCulture,"https://api.met.no/weatherapi/locationforecast/2.0/compact?lat={0:0.00}&lon={1:0.00}",city.Latitude,city.Longitude);
            try
            {
                using(var req=new HttpRequestMessage(HttpMethod.Get,url))
                {
                    DateTimeOffset modified;
                    if(old!=null && DateTimeOffset.TryParse(old.Modified,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out modified))req.Headers.IfModifiedSince=modified;
                    using(var response=await client.SendAsync(req,token))
                    {
                        CityForecast result=old;
                        if(response.StatusCode!=HttpStatusCode.NotModified || old==null)
                        {
                            response.EnsureSuccessStatusCode();
                            result=Parse(city.Id,await response.Content.ReadAsStringAsync());
                            result.Modified=response.Content.Headers.LastModified.HasValue?response.Content.Headers.LastModified.Value.ToString("R"):null;
                        }
                        var expiry = response.Content == null ? now : response.Content.Headers.Expires ?? now;
                        result.NextCheck=Math.Max(now.AddHours(3).ToUnixTimeSeconds(),expiry.ToUnixTimeSeconds());
                        cached[city.Id]=result;
                        retry.Remove(city.Id);
                        try{LocalFile.Write(FileFor(city),result);}catch(IOException){}catch(UnauthorizedAccessException){}
                        return result;
                    }
                }
            }
            catch {if(!token.IsCancellationRequested)retry[city.Id]=now.AddHours(3).ToUnixTimeSeconds();throw;}
        }
        internal static CityForecast Parse(string city,string json)
        {
            var response=CloudJson.Read<ForecastResponse>(json);
            var data=response==null?null:response.properties;
            DateTimeOffset issued;
            if(data==null || data.meta==null || !TryTime(data.meta.updated_at,out issued) || data.timeseries==null)throw new IOException("예보 자료를 읽을 수 없습니다.");
            var hours=new List<WeatherHour>();
            foreach(var p in data.timeseries)
            {
                DateTimeOffset at;
                if(p==null || p.data==null || p.data.instant==null || p.data.instant.details==null || !TryTime(p.time,out at))continue;
                var rain=p.data.next_1_hours;
                hours.Add(new WeatherHour {At=at.ToUnixTimeSeconds(),Celsius=p.data.instant.details.air_temperature,
                    RainMm=rain==null||rain.details==null?null:rain.details.precipitation_amount});
            }
            if(hours.Count==0)throw new IOException("시간별 예보가 없습니다.");
            return new CityForecast {City=city,Issued=issued.ToUnixTimeSeconds(),Hours=hours.OrderBy(h=>h.At).ToArray()};
        }
        private static bool TryTime(string value,out DateTimeOffset time)
        {return DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out time);}
        public void Dispose(){life.Cancel();client.Dispose();life.Dispose();}
    }
}
