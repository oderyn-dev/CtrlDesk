using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace CtrlDesk
{
    internal sealed class WeatherCity
    {
        internal readonly string Id, Name, Country, Zone, SearchText;
        internal readonly double Latitude, Longitude;
        private static readonly Lazy<WeatherCity[]> cities=new Lazy<WeatherCity[]>(ReadCities);
        private static readonly string[] common={"1591449","1581130","1566083","1835848","1838524","1850147"};
        private WeatherCity(string[] parts)
        {
            Id=parts[0];
            Country=parts[4];
            Zone=parts[7];
            var aliases=parts[3].Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);
            var korean=aliases.OrderBy(x=>x.Length).FirstOrDefault();
            if(Id=="1835848")korean="서울";
            if(Id=="1591449")korean="박닌";
            if(Id=="1566083")korean="호찌민";
            if(Id=="1850147")korean="도쿄";
            Name=String.IsNullOrEmpty(korean)?parts[1]:korean;
            Latitude=Double.Parse(parts[5],CultureInfo.InvariantCulture);
            Longitude=Double.Parse(parts[6],CultureInfo.InvariantCulture);
            SearchText=Fold(String.Join(" ",new[]{Name,parts[1],parts[2],parts[3],Country}));
        }
        private static string Fold(string text)
        {
            return new string((text??"").Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD)
                .Where(c=>CharUnicodeInfo.GetUnicodeCategory(c)!=UnicodeCategory.NonSpacingMark).ToArray()).Normalize(NormalizationForm.FormC);
        }
        private static WeatherCity[] ReadCities()
        {
            var result=new List<WeatherCity>();
            using(var input=typeof(WeatherCity).Assembly.GetManifestResourceStream("CtrlDesk.Cities.tsv.gz"))
            using(var zip=new GZipStream(input,CompressionMode.Decompress))
            using(var reader=new StreamReader(zip,Encoding.UTF8))
            {
                string line;
                while((line=reader.ReadLine())!=null)result.Add(new WeatherCity(line.Split('\t')));
            }
            return result.ToArray();
        }
        internal static WeatherCity Find(string id)
        { return String.IsNullOrEmpty(id)?null:cities.Value.FirstOrDefault(c=>c.Id==id); }
        internal static WeatherCity[] Search(string query)
        {
            var terms=Fold(query).Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
            if(terms.Length==0)return common.Select(Find).Where(c=>c!=null).ToArray();
            return cities.Value.Where(c=>terms.All(t=>c.SearchText.Contains(t))).Take(40).ToArray();
        }
        internal static WeatherCity Nearest(double latitude,double longitude)
        {
            if(Double.IsNaN(latitude)||Double.IsNaN(longitude)||Math.Abs(latitude)>90||Math.Abs(longitude)>180)return null;
            var factor=Math.Cos(latitude*Math.PI/180);
            double distance=Double.MaxValue;
            WeatherCity best=null;
            foreach(var city in cities.Value)
            {
                var dy=city.Latitude-latitude;
                if(Math.Abs(dy)>3)continue;
                var dx=Math.Abs(city.Longitude-longitude);
                dx=Math.Min(dx,360-dx)*factor;
                var d=dx*dx+dy*dy;
                if(d<distance) {distance=d;best=city;}
            }
            return distance<=2.25?best:null;
        }
        internal DateTime Local(DateTimeOffset time)
        {CalendarLibraries.Load();return LocalInZone(time,Zone);}
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static DateTime LocalInZone(DateTimeOffset time,string zone)
        {
            var tz=NodaTime.DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone)??NodaTime.DateTimeZone.Utc;
            return NodaTime.Instant.FromDateTimeOffset(time).InZone(tz).LocalDateTime.ToDateTimeUnspecified();
        }
        internal DateTimeOffset InstantAt(DateTime local)
        {
            CalendarLibraries.Load();
            return InZone(local, Zone);
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static DateTimeOffset InZone(DateTime local, string zone)
        {
            var tz = NodaTime.DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone) ?? NodaTime.DateTimeZone.Utc;
            return tz.AtLeniently(NodaTime.LocalDateTime.FromDateTime(local)).ToDateTimeOffset();
        }
        public override string ToString(){return Name+" · "+Country;}
    }
}
