using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace WorkCalendar
{
    internal static class FieldPlan
    {
        internal static readonly string[][] Checks={
            new[]{"전압강하 확인","차단기 보호협조 확인","예비 I/O 비율 확인","단자대 번호 중복 확인"},
            new[]{"절연저항 기록 확인","상회전 검수 기록 확인","E-Stop 인터록 검증 기록 확인"}};

        internal static bool IsWorkday(DateTime day,int country)
        {
            bool weekday=day.DayOfWeek!=DayOfWeek.Saturday && day.DayOfWeek!=DayOfWeek.Sunday;
            bool korea=weekday && CalendarHolidays.Name(day,false)=="";
            bool vn=(weekday || day.Date==new DateTime(2026,1,10) || day.Date==new DateTime(2026,8,22)) && CalendarHolidays.Name(day,true)=="";
            return country==1?korea:country==2?vn:korea&&vn;
        }
        private static string Key(string kind,string text,int index)
        {using(var hash=SHA256.Create()) {
            return kind+"-"+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(text.Trim().Normalize().ToUpperInvariant()))).Replace("-","")+"-"+index;
        }}
        internal static PlannerTask[] Checklist(int group,DateTime day)
        {
            var key=PlannerStore.DayKey(day);
            return Checks[group].Select((title,i)=>new PlannerTask {Id=Key("check",key+"-"+group,i),Title=title,DueDay=key,Category=WorkCategory.Task}).ToArray();
        }
        internal static string Countdown(DateTime due,DateTime today)
        {var days=(due.Date-today.Date).Days;return days==0?"D-Day":(days<0?"D+":"D-")+Math.Abs(days).ToString(CultureInfo.InvariantCulture);}
    }
}
