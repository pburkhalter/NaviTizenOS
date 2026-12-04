using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Util;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// Requests' words (owner 2026-11-29, H2, drafts s1–s4; Android's RequestText in Requests.kt): the state of a title as a
    /// chip, a request's and a problem's lines. Shared by the pages, the search and every design (Fokus draws them in its
    /// own look); no views here. Icons are Ansehen's line icons by name (<see cref="Navi.Kit.LineIcons"/>).
    /// </summary>
    static class RequestText
    {
        /// <summary>A chip: its icon, its label, an action (light, „+ Anfragen ›“) or a state (dark).</summary>
        public sealed class Chip
        {
            public readonly string Icon, Label;
            public readonly bool Action;
            public Chip(string icon, string label, bool action) { Icon = icon; Label = label; Action = action; }
        }

        public static string Kind(MediaKind k) => T(k == MediaKind.Series ? "search.kind.series" : "search.kind.movie");

        /// <summary>„Film · 2024“.</summary>
        public static string KindYear(RequestTitle r) =>
            MediaText.Join(Kind(r.Kind), r.Year > 0 ? r.Year.ToString(CultureInfo.InvariantCulture) : "");

        /// <summary>s2's chips: ✓ Verfügbar, ◐ Teilweise verfügbar, 🕓 Angefragt, ⤓ Wird geladen · 45 %, + Anfragen ›.</summary>
        public static Chip ChipOf(RequestTitle r)
        {
            switch (r.Status)
            {
                case Availability.Available: return new Chip("check", T("requests.status.available"), false);
                case Availability.Partial: return new Chip("half", T("requests.status.partial"), false);
                case Availability.Requested: return new Chip("clock", T("requests.status.requested"), false);
                case Availability.Processing:
                    return r.Progress >= 0f ? new Chip("download", T("requests.status.loading", Percent(r.Progress)), false)
                        : new Chip("clock", T("requests.status.requested"), false);
                case Availability.Blocked: return new Chip("remove", T("requests.status.blocked"), false);
                default: return new Chip("plus", T("requests.action.request"), true);
            }
        }

        public static int Percent(float p) => (int)(Math.Max(0f, Math.Min(1f, p)) * 100);

        /// <summary>„Staffel 2“, „Staffel 3 und 4“, „Staffeln 1, 2 und 3“; "" for none.</summary>
        public static string Seasons(IReadOnlyList<int> list)
        {
            switch (list.Count)
            {
                case 0: return "";
                case 1: return T("requests.season", list[0]);
                case 2: return T("requests.seasons_two", list[0], list[1]);
                default: return T("requests.seasons", string.Join(", ", list.Take(list.Count - 1)), list[list.Count - 1]);
            }
        }

        /// <summary>„vor 5 Min.“, „vor 2 Std.“, „am 24. Nov.“; "" for an unknown time.</summary>
        public static string Moment(long ms, long now = 0)
        {
            if (ms <= 0L) return "";
            if (now == 0) now = Clock.NowMs;
            long min = (now - ms) / 60_000L;
            if (min < 1) return T("requests.when.now");
            if (min < 60) return T("requests.when.minutes", min);
            if (min < 24 * 60) return T("requests.when.hours", min / 60);
            return T("requests.when.day", MediaText.Day(ms));
        }

        /// <summary>„heute“, „gestern“, „24. Nov.“ (Verfügbar seit …).</summary>
        public static string Since(long ms, long now = 0)
        {
            if (now == 0) now = Clock.NowMs;
            long d = (now - ms) / 86_400_000L;
            return d <= 0 ? T("time.today") : d == 1 ? T("time.yesterday") : MediaText.Day(ms);
        }

        /// <summary>s3's left line: „Serie · Staffel 2 · angefragt am 24. Nov.“, „Film · 4K · angefragt vor 5 Min.“.</summary>
        public static string Line(MediaRequest r, long now = 0)
        {
            var m = Moment(r.RequestedAt, now);
            return MediaText.Join(Kind(r.Title.Kind), Seasons(r.Seasons), r.Is4k ? "4K" : "", m.Length > 0 ? T("requests.asked", m) : "");
        }

        public static string IssueKindOf(IssueKind k)
        {
            switch (k)
            {
                case IssueKind.Video: return T("requests.issue.video");
                case IssueKind.Audio: return T("requests.issue.audio");
                case IssueKind.Subtitles: return T("requests.issue.subtitles");
                default: return T("requests.issue.other");
            }
        }

        /// <summary>„Problem · Staffel 2, Folge 4 · gemeldet vor 2 Min.“.</summary>
        public static string IssueLine(MediaIssue i, long now = 0)
        {
            var m = Moment(i.CreatedAt, now);
            var at = i.Episode > 0 ? T("requests.issue.episode", i.Season, i.Episode) : i.Season > 0 ? T("requests.season", i.Season) : "";
            return MediaText.Join(T("requests.problem"), at, m.Length > 0 ? T("requests.reported", m) : "");
        }

        /// <summary>s3's right side of a request: its icon, the state, under it a hint (or the bar: [Progress] ≥ 0); [Link] a ›.</summary>
        public sealed class State
        {
            public readonly string Icon, Text, Hint;
            public readonly float Progress;
            public readonly bool Link;
            public State(string icon, string text, string hint, float progress = -1f, bool link = false)
            { Icon = icon; Text = text; Hint = hint; Progress = progress; Link = link; }
        }

        public static State StateOf(MediaRequest r, long now = 0)
        {
            if (r.State == RequestState.Declined) return new State("remove", T("requests.state.declined"), T("requests.state.declined_hint"));
            if (r.State == RequestState.Failed) return new State("warn", T("requests.state.failed"), T("requests.state.failed_hint"));
            if (r.Title.Status == Availability.Available || r.State == RequestState.Completed && r.Title.Status != Availability.Partial)
                return new State("check", r.AvailableAt > 0 ? T("requests.state.available_since", Since(r.AvailableAt, now)) : T("requests.status.available"),
                    T("requests.state.in_library"), link: r.Title.LibraryId != null);
            if (r.Progress >= 0f)
                return new State("download", MediaText.Join(T("requests.state.downloading", Percent(r.Progress)),
                    r.MinutesLeft > 0 ? T("requests.state.minutes_left", r.MinutesLeft) : ""), "", r.Progress);
            if (r.Title.Status == Availability.Partial)
                return new State("half", T("requests.status.partial"), T("requests.state.partial_hint"), link: r.Title.LibraryId != null);
            if (r.State == RequestState.Pending) return new State("clock", T("requests.state.pending"), T("requests.state.pending_hint"));
            return new State("search", T("requests.state.searching"), T("requests.state.searching_hint"));
        }

        public static State IssueStateOf(MediaIssue i) => new State("warn", T("requests.state.reported"),
            MediaText.Join(IssueKindOf(i.Kind), T(i.Open ? "requests.issue.open" : "requests.issue.resolved")));

        /// <summary>The title a request or a problem is about (null: neither).</summary>
        public static RequestTitle TitleOf(object entry) => (entry as MediaRequest)?.Title ?? (entry as MediaIssue)?.Title;
    }
}
