using System;
using System.Collections.Generic;

namespace CtrlDesk
{
    // KASI annual almanacs; the 2026 MPM amendment; Vietnam government holiday notices.
    // VN uses its published five-day-week schedule for Tet and compensatory holidays.
    internal static class CalendarHolidays
    {
        private static readonly Dictionary<DateTime, string> Korea = new Dictionary<DateTime, string>();
        private static readonly Dictionary<DateTime, string> Vietnam = new Dictionary<DateTime, string>();

        static CalendarHolidays()
        {
            for (var year = 2026; year <= 2027; year++)
            {
                Add(Korea, year, "신정", 101);
                Add(Korea, year, "삼일절", 301);
                Add(Korea, year, "노동절", 501);
                Add(Korea, year, "어린이날", 505);
                Add(Korea, year, "현충일", 606);
                Add(Korea, year, "제헌절", 717);
                Add(Korea, year, "광복절", 815);
                Add(Korea, year, "개천절", 1003);
                Add(Korea, year, "한글날", 1009);
                Add(Korea, year, "성탄절", 1225);
                Add(Vietnam, year, "신정", 101);
                Add(Vietnam, year, "통일절", 430);
                Add(Vietnam, year, "노동절", 501);
                Add(Vietnam, year, "국경일", 902);
                Add(Vietnam, year, "문화의 날", 1124);
            }
            Add(Korea, 2026, "설 연휴", 216,218);
            Add(Korea, 2026, "설날", 217);
            Add(Korea, 2026, "삼일절 대체", 302);
            Add(Korea, 2026, "부처님오신날", 524);
            Add(Korea, 2026, "부처님오신날 대체", 525);
            Add(Korea, 2026, "지방선거", 603);
            Add(Korea, 2026, "광복절 대체", 817);
            Add(Korea, 2026, "추석 연휴", 924,926);
            Add(Korea, 2026, "추석", 925);
            Add(Korea, 2026, "개천절 대체", 1005);
            Add(Korea, 2027, "설 연휴", 206,208);
            Add(Korea, 2027, "설날", 207);
            Add(Korea, 2027, "설 대체", 209);
            Add(Korea, 2027, "노동절 대체", 503);
            Add(Korea, 2027, "부처님오신날", 513);
            Add(Korea, 2027, "제헌절 대체", 719);
            Add(Korea, 2027, "광복절 대체", 816);
            Add(Korea, 2027, "추석 연휴", 914,916);
            Add(Korea, 2027, "추석", 915);
            Add(Korea, 2027, "개천절 대체", 1004);
            Add(Korea, 2027, "한글날 대체", 1011);
            Add(Korea, 2027, "성탄절 대체", 1227);
            Add(Vietnam, 2026, "뗏 연휴", 216,218,219,220);
            Add(Vietnam, 2026, "뗏", 217);
            Add(Vietnam, 2026, "훙왕 기일", 426);
            Add(Vietnam, 2026, "훙왕 기일 대체", 427);
            Add(Vietnam, 2026, "국경일 연휴", 901);
            Add(Vietnam, 2026, "공공기관 교대 휴무", 102, 831);
            Add(Vietnam, 2027, "뗏 연휴", 204,205,207,208);
            Add(Vietnam, 2027, "뗏", 206);
            Add(Vietnam, 2027, "뗏 대체", 209,210);
            Add(Vietnam, 2027, "훙왕 기일", 416);
            Add(Vietnam, 2027, "노동절 대체", 503);
            Add(Vietnam, 2027, "보훈의 날", 727);
            Add(Vietnam, 2027, "국경일 연휴", 903);
        }

        private static void Add(Dictionary<DateTime,string> dates, int year, string name, params int[] days)
        {
            foreach (var day in days) dates.Add(new DateTime(year, day / 100, day % 100), name);
        }

        internal static string Name(DateTime date, bool vietnam)
        {
            string value;
            return (vietnam ? Vietnam : Korea).TryGetValue(date.Date, out value) ? value : "";
        }
    }
}
