using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CtrlDesk
{
    public sealed class MeetingReviewEntry
    {
        public string Id { get; set; }
        public string Kind { get; set; }
        public string RecordedUtc { get; set; }
        public string ReceivedAt { get; set; }
        public string Text { get; set; }
        public string Owner { get; set; }
        public string CheckDay { get; set; }
        public MeetingEvidence Evidence { get; set; }
    }

    internal static class MeetingReview
    {
        internal const string Reply = "reply", Requested = "requested", FollowUp = "followup";
        internal const string Approved = "approved", Changes = "changes", Held = "held", Resubmitted = "resubmitted", Reopened = "reopened";

        internal static string Label(string kind)
        {
            switch (kind)
            {
                case Reply: return "답장 수신";
                case Requested: return "검토 요청";
                case FollowUp: return "담당·확인일 변경";
                case Approved: return "승인";
                case Changes: return "수정 요청";
                case Held: return "보류";
                case Resubmitted: return "재제출";
                case Reopened: return "재개";
                default: return "";
            }
        }

        internal static string Status(MeetingRecord m)
        {
            switch (m.ReviewState)
            {
                case Approved: case Changes: case Held: return Label(m.ReviewState);
                case Reopened: case Resubmitted: return "판정 대기";
                default:
                    if (!String.IsNullOrWhiteSpace(m.Answer)) return "답장 수신 · 판정 대기";
                    return String.IsNullOrWhiteSpace(m.Question) && String.IsNullOrWhiteSpace(m.CheckDay) ? "" : "회신 대기";
            }
        }

        internal static bool Pending(MeetingRecord m) { return m.ReviewState != Approved && Status(m).Length > 0; }

        internal static string[] Actions(MeetingRecord m)
        {
            switch (m.ReviewState)
            {
                case Approved: case Held: return new[] { Reopened };
                case Changes: return new[] { Resubmitted, Held, Approved };
                default: return new[] { Changes, Held, Approved };
            }
        }

        internal static MeetingReviewEntry[] History(MeetingRecord m)
        {
            if (m == null) return new MeetingReviewEntry[0];
            var known = m.ReviewHistory ?? new MeetingReviewEntry[0];
            if (String.IsNullOrWhiteSpace(m.Answer) || known.Any(x => x.Kind == Reply && x.Text == m.Answer)) return known;
            // Older planners stored one reply, without a receipt time or an associated revision.
            using (var sha = SHA256.Create())
            {
                var id = "legacy-" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(m.Answer))).Replace("-", "");
                return new[] { new MeetingReviewEntry { Id = id, Kind = Reply, Text = m.Answer } }.Concat(known).ToArray();
            }
        }

        internal static string ReceiptTime(string input)
        {
            var text = (input ?? "").Trim();
            if (text.Length == 0) return null;
            DateTime day;
            if (DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) return text;
            DateTimeOffset instant;
            if (DateTimeOffset.TryParseExact(text, "yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out instant))
                return instant.ToString("o", CultureInfo.InvariantCulture);
            if (DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out day) &&
                !TimeZoneInfo.Local.IsInvalidTime(day) && !TimeZoneInfo.Local.IsAmbiguousTime(day))
                return new DateTimeOffset(day, TimeZoneInfo.Local.GetUtcOffset(day)).ToString("o", CultureInfo.InvariantCulture);
            throw new PlannerInputException("수신 일시는 2026-12-08 또는 2026-12-08 14:20 형식으로 입력하세요. 시차를 지정하려면 +09:00처럼 덧붙이세요.");
        }

        internal static string ReceiptLabel(string value)
        {
            if (String.IsNullOrEmpty(value)) return "";
            DateTimeOffset at;
            return DateTimeOffset.TryParseExact(value, "o", CultureInfo.InvariantCulture, DateTimeStyles.None, out at)
                ? at.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture) : value;
        }

        internal static string LocalStamp(MeetingReviewEntry item)
        {
            DateTimeOffset at;
            return DateTimeOffset.TryParse(item.RecordedUtc, CultureInfo.InvariantCulture, DateTimeStyles.None, out at)
                ? at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "";
        }

        internal static string EvidenceLabel(MeetingEvidence f)
        {
            return f == null ? "" : UnifiedSearch.Join(f.Revision, f.FileName, f.Location, f.PdfPage.HasValue ? "PDF " + f.PdfPage.Value + "쪽" : "");
        }

        internal static MeetingEvidence Match(MeetingRecord m, MeetingEvidence reference)
        {
            if (reference == null || String.IsNullOrEmpty(reference.Digest)) return null;
            return (m.Files ?? new MeetingEvidence[0]).FirstOrDefault(f => f.SameReference(reference));
        }

        internal static CalendarEntry CheckEntry(MeetingRecord m)
        {
            DateTime day;
            if (!Pending(m) || !DateTime.TryParseExact(m.CheckDay, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) return null;
            var title = Status(m) == "회신 대기" ? "회신 확인" : m.ReviewState == Changes ? "수정 확인" : m.ReviewState == Held ? "보류 확인" : "판정 확인";
            return new CalendarEntry { Id = "review-check:" + m.EventId, ReviewMeetingId = m.EventId,
                Title = title + " · " + m.Title, Start = day, End = day == DateTime.MaxValue.Date ? day : day.AddDays(1),
                AllDay = true, ShowAsFree = true, Activity = DesignActivity.Approval,
                Description = UnifiedSearch.Join(Status(m), m.Owner, m.Question), Calendar = "회의 후속 확인" };
        }

        internal static void Validate(MeetingRecord m)
        {
            if (!String.IsNullOrEmpty(m.ReviewState) && !new[] { Changes, Held, Approved, Reopened, Resubmitted }.Contains(m.ReviewState))
                throw new InvalidDataException("회의의 검토 상태를 확인하세요.");
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in m.ReviewHistory ?? new MeetingReviewEntry[0])
            {
                DateTimeOffset stamp;
                if (item == null || String.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id) || Label(item.Kind).Length == 0 ||
                    (String.IsNullOrEmpty(item.RecordedUtc)
                        ? !(item.Kind == Reply && item.Id.StartsWith("legacy-", StringComparison.Ordinal))
                        : !DateTimeOffset.TryParseExact(item.RecordedUtc, "o", CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp)) ||
                    item.Evidence != null && item.Evidence.PdfPage.HasValue && item.Evidence.PdfPage.Value < 1)
                    throw new InvalidDataException("회의 검토 이력의 종류, 날짜 또는 판본을 확인하세요.");
                if (!String.IsNullOrEmpty(item.ReceivedAt))
                {
                    DateTime receiptDay;
                    if (item.Kind != Reply || (!DateTime.TryParseExact(item.ReceivedAt, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out receiptDay) &&
                        !DateTimeOffset.TryParseExact(item.ReceivedAt, "o", CultureInfo.InvariantCulture, DateTimeStyles.None, out stamp)))
                        throw new InvalidDataException("회의 답장의 수신 일시를 확인하세요.");
                }
                if (!String.IsNullOrEmpty(item.CheckDay)) PlannerStore.ParseDay(item.CheckDay);
            }
        }
    }

    internal sealed partial class PlannerStore
    {
        internal MeetingRecord SaveMeetingReview(MeetingRecord draft, string reply, string decision, MeetingEvidence evidence, string receivedAt = null)
        {
            if (String.IsNullOrWhiteSpace(draft.EventId)) throw new PlannerInputException("먼저 회의를 선택하세요.");
            CheckMeetingDate(draft.EventId, draft.Day);
            var current = Meetings.FirstOrDefault(m => m.EventId == draft.EventId);
            var saved = draft.Copy();
            if (current != null)
            {
                saved.Agenda = current.Agenda;
                saved.Decisions = current.Decisions;
                saved.NextActions = current.NextActions;
                saved.ActionIds = current.ActionIds;
                var files = (current.Files ?? new MeetingEvidence[0]).ToList();
                foreach (var file in draft.Files ?? new MeetingEvidence[0])
                    if (!files.Any(f => f.SameReference(file))) files.Add(file);
                saved.Files = files.ToArray();
                if (draft.HasReviewBaseline)
                {
                    if (draft.Owner == draft.OriginalOwner) saved.Owner = current.Owner;
                    if (draft.CheckDay == draft.OriginalCheckDay) saved.CheckDay = current.CheckDay;
                    if (decision != null && (draft.ReviewState != current.ReviewState ||
                        draft.OriginalReviewId != current.LastReviewId))
                        throw new PlannerInputException("회의에 새 검토 기록이 있습니다. 다시 열어 최신 내용을 확인하세요.");
                }
            }
            saved.Answer = current == null ? null : current.Answer;
            saved.ReviewState = current == null ? null : current.ReviewState;
            if (!String.IsNullOrEmpty(saved.CheckDay)) ParseDay(saved.CheckDay);
            if (decision != null && !MeetingReview.Actions(saved).Contains(decision))
                throw new PlannerInputException("현재 검토 상태에서 선택할 수 없는 판정입니다.");
            var receipt = MeetingReview.ReceiptTime(receivedAt);
            if (receipt != null && String.IsNullOrWhiteSpace(reply)) throw new PlannerInputException("수신 일시와 함께 받은 회신 내용을 입력하세요.");
            var history = MeetingReview.History(current).ToList();
            var stamp = DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            var reference = evidence == null ? null : new MeetingEvidence { FileName = evidence.FileName, Revision = evidence.Revision,
                Location = evidence.Location, PdfPage = evidence.PdfPage, Digest = evidence.Digest };
            Action<string, string> append = delegate(string kind, string text)
            {
                history.Add(new MeetingReviewEntry { Id = Guid.NewGuid().ToString("N"), Kind = kind, RecordedUtc = stamp,
                    ReceivedAt = kind == MeetingReview.Reply ? receipt : null, Text = text, Owner = saved.Owner, CheckDay = saved.CheckDay, Evidence = reference });
            };
            reply = (reply ?? "").Trim();
            var lastReply = history.LastOrDefault(h => h.Kind == MeetingReview.Reply);
            var repeatedSave = current != null && draft.HasReviewBaseline && current.LastReviewId != draft.OriginalReviewId &&
                lastReply != null && reply == lastReply.Text && receipt == lastReply.ReceivedAt;
            if (reply.Length > 0 && !repeatedSave)
            {
                saved.Answer = reply;
                append(MeetingReview.Reply, saved.Answer);
            }
            if (decision != null)
            {
                append(decision, null);
                saved.ReviewState = decision;
                if (decision == MeetingReview.Approved) saved.CheckDay = null;
            }
            if (String.IsNullOrWhiteSpace(reply) && decision == null && MeetingReview.Pending(saved))
            {
                if (current == null || MeetingReview.Status(current).Length == 0) append(MeetingReview.Requested, saved.Question);
                else if (saved.Owner != current.Owner || saved.CheckDay != current.CheckDay) append(MeetingReview.FollowUp, null);
            }
            saved.ReviewHistory = history.ToArray();
            Commit(new PlannerDocument { Appointments = document.Appointments, Tasks = document.Tasks,
                Meetings = Meetings.Where(m => m.EventId != saved.EventId).Concat(new[] { saved }).ToArray() });
            return saved.ForEditing();
        }
    }
}
