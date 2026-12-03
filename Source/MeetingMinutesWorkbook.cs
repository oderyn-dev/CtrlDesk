using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace WorkCalendar
{
    internal static class MeetingMinutesWorkbook
    {
        private const string SheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private static readonly Regex Escaped = new Regex(@"_x[0-9a-fA-F]{4}_", RegexOptions.IgnoreCase);

        internal static string FileName(CalendarEntry meeting)
        {
            var invalid = Path.GetInvalidFileNameChars();
            var title = String.Concat((meeting.Title ?? "").Select(c => invalid.Contains(c) ? '_' : c)).Trim().TrimEnd('.');
            var info = new StringInfo(title);
            if (info.LengthInTextElements > 70) title = info.SubstringByTextElements(0, 70);
            return meeting.OccurrenceDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "_" + title + "_회의록.xlsx";
        }

        internal static string Time(CalendarEntry meeting)
        {
            if (meeting.OriginStart.HasValue) return AppointmentTime.Dual(meeting);
            if (meeting.WeekOnly) return "요일 미정";
            if (meeting.AllDay) return meeting.LastDay <= meeting.Start.Date ? "종일" : "종일 · " + meeting.LastDay.ToString("yyyy-MM-dd") + "까지";
            if (meeting.End <= meeting.Start) return meeting.Start.ToString("HH:mm");
            return meeting.Start.ToString("HH:mm") + " – " + meeting.End.ToString(meeting.Start.Date == meeting.End.Date ? "HH:mm" : "yyyy-MM-dd HH:mm");
        }

        internal static void Write(string path, CalendarEntry meeting, MeetingRecord note)
        {
            path = Path.GetFullPath(path);
            var pending = Path.Combine(Path.GetDirectoryName(path), "." + Guid.NewGuid().ToString("N") + ".xlsx");
            try
            {
                using (var template = typeof(MeetingMinutesWorkbook).Assembly.GetManifestResourceStream("WorkCalendar.MeetingMinutes.xlsx"))
                using (var target = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    template.CopyTo(target);
                using (var package = Package.Open(pending, FileMode.Open, FileAccess.ReadWrite))
                {
                    var part = package.GetPart(new Uri("/xl/worksheets/sheet1.xml", UriKind.Relative));
                    var xml = Load(part);
                    var data = (XmlElement)xml.GetElementsByTagName("sheetData", SheetNs)[0];
                    var rows = data.ChildNodes.OfType<XmlElement>().ToDictionary(r => Int32.Parse(r.GetAttribute("r"), CultureInfo.InvariantCulture));
                    TextCell(Cell(rows[2], "B"), meeting.Title);
                    rows[2].SetAttribute("ht", Math.Min(400, Math.Max(32, 20 * Math.Ceiling((double)Width(meeting.Title ?? "") / 75))).ToString(CultureInfo.InvariantCulture));
                    var date = Cell(rows[5], "C");
                    date.RemoveAttribute("t");
                    date.InnerText = "";
                    var number = xml.CreateElement("v", SheetNs);
                    // Excel's 1900 date system has a fictitious leap day at serial 60.
                    var serial = meeting.OccurrenceDay.ToOADate() - (meeting.OccurrenceDay < new DateTime(1900, 3, 1) ? 1 : 0);
                    number.InnerText = serial.ToString(CultureInfo.InvariantCulture);
                    date.AppendChild(number);
                    if (meeting.WeekOnly) TextCell(Cell(rows[5], "B"), "해당 주");
                    else if (meeting.TimeZoneId != null) TextCell(Cell(rows[5], "B"), meeting.TimeZoneId == AppointmentTime.Seoul ? "서울 날짜" : "박닌 날짜");
                    TextCell(Cell(rows[6], "C"), Time(meeting));
                    TextCell(Cell(rows[7], "C"), meeting.Location);
                    var body = rows[9];
                    var spacer = rows[10];
                    foreach (var pair in rows.Where(p => p.Key >= 9)) data.RemoveChild(pair.Value);
                    int row = 9;
                    row = Section(data, body, row, "안건", note.Agenda);
                    data.AppendChild(CopyRow(spacer, row++));
                    row = Section(data, body, row, "결정 사항", note.Decisions);
                    data.AppendChild(CopyRow(spacer, row++));
                    row = Section(data, body, row, "할 일", note.NextActions);
                    var dimension = xml.GetElementsByTagName("dimension", SheetNs).OfType<XmlElement>().FirstOrDefault();
                    if (dimension != null) dimension.SetAttribute("ref", "A1:C" + (row - 1));
                    Save(part, xml);
                    var book = package.GetPart(new Uri("/xl/workbook.xml", UriKind.Relative));
                    var workbook = Load(book);
                    foreach (var name in workbook.GetElementsByTagName("definedName", SheetNs).OfType<XmlElement>())
                        if (name.GetAttribute("name") == "_xlnm.Print_Area") name.InnerText = "'회의록'!$B$2:$C$" + (row - 1);
                    Save(book, workbook);
                }
                if (File.Exists(path)) File.Replace(pending, path, null); else File.Move(pending, path);
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }

        private static XmlDocument Load(PackagePart part)
        {
            var doc = new XmlDocument { XmlResolver = null };
            using (var stream = part.GetStream(FileMode.Open, FileAccess.Read)) doc.Load(stream);
            return doc;
        }

        private static void Save(PackagePart part, XmlDocument doc)
        { using (var stream = part.GetStream(FileMode.Create, FileAccess.Write)) doc.Save(stream); }

        private static XmlElement Cell(XmlElement row, string column)
        { return row.ChildNodes.OfType<XmlElement>().First(c => c.GetAttribute("r") == column + row.GetAttribute("r")); }

        private static void TextCell(XmlElement cell, string value)
        {
            cell.InnerText = "";
            cell.SetAttribute("t", "inlineStr");
            var inline = cell.OwnerDocument.CreateElement("is", SheetNs);
            var text = cell.OwnerDocument.CreateElement("t", SheetNs);
            var space = cell.OwnerDocument.CreateAttribute("xml", "space", "http://www.w3.org/XML/1998/namespace");
            space.Value = "preserve";
            text.Attributes.Append(space);
            var literal = Escaped.Replace(value ?? "", m => "_x005F_" + m.Value.Substring(1));
            text.InnerText = Regex.Replace(literal, @"[\x00-\x08\x0B\x0C\x0E-\x1F\uFFFE\uFFFF]", m => "_x" + ((int)m.Value[0]).ToString("X4") + "_");
            inline.AppendChild(text); cell.AppendChild(inline);
        }

        private static XmlElement CopyRow(XmlElement template, int index)
        {
            var row = (XmlElement)template.CloneNode(true);
            row.SetAttribute("r", index.ToString(CultureInfo.InvariantCulture));
            foreach (var cell in row.ChildNodes.OfType<XmlElement>())
                cell.SetAttribute("r", cell.GetAttribute("r").TrimEnd("0123456789".ToCharArray()) + index);
            return row;
        }

        private static int Width(string value) { return value.Sum(c => c > 255 ? 2 : 1); }

        // Long paragraphs continue on the next row, keeping the text legible in Excel and on paper.
        private static IEnumerable<string> Paragraphs(string value)
        {
            foreach (var line in (value ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
            {
                int start = 0, width = 0;
                var letters = StringInfo.GetTextElementEnumerator(line);
                while (letters.MoveNext())
                {
                    var word = letters.GetTextElement();
                    if (width >= 450)
                    {
                        yield return line.Substring(start, letters.ElementIndex - start);
                        start = letters.ElementIndex; width = 0;
                    }
                    width += Width(word);
                }
                yield return line.Substring(start);
            }
        }

        private static int Section(XmlElement data, XmlElement template, int row, string label, string value)
        {
            bool first = true;
            foreach (var line in Paragraphs(value))
            {
                if (row > 1048576) throw new IOException("회의록 내용이 Excel 시트의 최대 행 수를 넘었습니다.");
                var next = CopyRow(template, row++);
                TextCell(Cell(next, "B"), first ? label : "");
                TextCell(Cell(next, "C"), line);
                var lines = Math.Max(1, Math.Ceiling(Width(line) / 64.0));
                next.SetAttribute("ht", Math.Min(405, Math.Max(first ? 34 : 18, lines * 17 + 5)).ToString(CultureInfo.InvariantCulture));
                next.SetAttribute("customHeight", "1");
                data.AppendChild(next);
                first = false;
            }
            return row;
        }
    }
}
