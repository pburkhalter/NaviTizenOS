using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core.Content;
using Navi.Core.Navigation;
using Navi.Core.Util;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Kit
{
    /// <summary>
    /// The bell's behaviour, the same in every design (owner 2026-12-04; Android's NotifyBell, 1f2ae65): a design's header
    /// makes the <see cref="BellTool"/> and its <see cref="NotifyPanel"/> and hands both here (<see cref="Attach"/>); this
    /// keeps the dot on the bell, polls through the shell's minute (<see cref="Ticker"/>: only while Navi is in front; not
    /// while a film plays), opens the list over the page (above the pages, under the header: the header stays bright),
    /// marks it read, and acts on its rows: a title opens its details in the library, a problem runs its one action. Back
    /// closes the list with the focus back on the bell (<see cref="Back"/>); another page shown (the Menu key, the API)
    /// closes it. Nothing pops up by itself.
    ///
    /// Tizen: the list is built ahead in calm steps a while after the start (<see cref="GrowAfterMs"/>; its first opening only
    /// binds), and kept; the focus stays inside it (<see cref="NotifyPanel.Move"/>, <see cref="Modal"/>).
    /// </summary>
    sealed class NotifyBell : NotifyPanel.IActions
    {
        /// <summary>The list is built ahead this long after the start (after Start's cards and the pages).</summary>
        const int GrowAfterMs = 8000;

        readonly IPageHost host;
        /// <summary>The design's chrome over the pages: the list goes in under its header (the header stays bright).</summary>
        readonly View root;
        readonly Func<NotifyPanel> make;
        readonly List<BellTool> bells = new List<BellTool>();
        NotifyPanel panel;
        bool open, growing;
        Screen openedOn;
        BellTool openedBy;
        /// <summary>What was unread when the list opened (its rows keep their dots while it shows).</summary>
        readonly HashSet<string> dots = new HashSet<string>();

        /// <summary>The header's bell.</summary>
        public BellTool Bell => bells[0];

        /// <summary>The list shows: the focus stays in it, the page's items are out of reach (the pointer's too).</summary>
        public bool Modal => open;

        NotifyBell(IPageHost host, View root, BellTool bell, Func<NotifyPanel> make)
        {
            this.host = host;
            this.root = root;
            this.make = make;
            openedBy = bell;
            AddBell(bell);
            Notifications.Listen(this, Changed);
            Changed();
            MainTimer.After(GrowAfterMs, () => Ui.Post(GrowWhenCalm));
        }

        /// <summary>The start's warm-up still waits for Start or for calm (App's): the list's steps wait for it (perf round 2026-12-05).</summary>
        public static Func<bool> StartBusy = () => false;

        void GrowWhenCalm()
        {
            if (StartBusy()) { MainTimer.After(1000, () => Ui.Post(GrowWhenCalm)); return; }
            GrowAhead();
        }

        /// <summary>
        /// Wires [bell] (in the header, a child of [root]: the list goes under it) with the list [make] builds; [ticker] drives
        /// the polling. One per app (its kit).
        /// </summary>
        public static NotifyBell Attach(IPageHost host, View root, BellTool bell, Ticker ticker, Func<NotifyPanel> make)
        {
            var b = new NotifyBell(host, root, bell, make);
            ticker.Listen(b.Tick);
            return b;
        }

        /// <summary>A page's own bell (a page with its own header) does the same as the header's. Once each.</summary>
        public void AddBell(BellTool b)
        {
            if (bells.Contains(b)) return;
            bells.Add(b);
            b.Ok = () => { if (!open) Open(b); else Close(focusBell: true); };
            b.Dot = Notifications.Unread() > 0;
        }

        /// <summary>The shell's minute (also when Navi comes to the front): the polling rule; nothing while a film plays.</summary>
        void Tick()
        {
            if (Playback.PlayerScreen.Active) return;
            Notifications.Tick();
        }

        /// <summary>The header's profile initial was refreshed: perhaps another profile, whose bell is asked for at once.</summary>
        public void ProfileMaybeChanged()
        {
            if (Notifications.ProfileMaybeChanged()) Changed();
        }

        /// <summary>[s] is shown: a list opened over another page closes (the Menu key, a page opened through the API).</summary>
        public void OnShow(Screen s)
        {
            if (open && s != openedOn) Close(focusBell: false);
        }

        /// <summary>Back while the list shows closes it (the focus back on the bell); false otherwise.</summary>
        public bool Back()
        {
            if (!open) return false;
            Close(focusBell: true);
            return true;
        }

        /// <summary>What the focus may reach besides the page's: the list's items while it shows, else the bells.</summary>
        public void Focusables(List<IFocusItem> into)
        {
            if (open) into.AddRange(panel.Focusables);
        }

        // ---- the list --------------------------------------------------------------------------------------------------

        NotifyPanel Panel()
        {
            if (panel != null) return panel;
            panel = make();
            panel.Actions = this;
            panel.Names = NameOf;
            // Above the pages, under the header (it stays bright).
            root.Add(panel);
            panel.LowerToBottom();
            return panel;
        }

        /// <summary>Built ahead in calm steps (<see cref="Ui.Later"/>): the frame, then a row of the pool a step.</summary>
        void GrowAhead()
        {
            if (growing || panel != null && !panel.Grow()) return;
            growing = true;
            Ui.Later(() =>
            {
                bool more = Panel().Grow();
                if (!more) growing = false;
                return more;
            });
        }

        void Changed()
        {
            bool dot = Notifications.Unread() > 0;
            foreach (var b in bells) b.Dot = dot;
            if (!open) return;
            var s = Notifications.Current();
            // New while the list shows: their rows get the dot too, and they are read at once.
            bool fresh = false;
            foreach (var e in s.Available) if (e.Mine && !e.Read && dots.Add("r:" + e.RequestId)) fresh = true;
            int at = panel.FocusedIndex();
            var target = panel.Bind(s, dots, at >= 0 ? at : NotifyPanel.FirstRow);
            if (target != null && (at >= 0 || !(host.Focused is FocusItem f) || !panel.Owns(f))) Basics.RequestFocus(target);
            if (fresh || s.Unread > 0) Notifications.MarkRead();
        }

        void Open(BellTool by)
        {
            var s = Notifications.Current();
            dots.Clear();
            foreach (var e in s.Available) if (e.Mine && !e.Read) dots.Add("r:" + e.RequestId);
            var p = Panel();
            var target = p.Bind(s, dots, NotifyPanel.FirstRow);
            p.Show();
            open = true;
            openedOn = host.Current;
            openedBy = by;
            by.Open = true;
            if (target != null) Basics.RequestFocus(target);
            Notifications.MarkRead();
            Notifications.Refresh("open");
        }

        void Close(bool focusBell)
        {
            if (!open) return;
            open = false;
            openedOn = null;
            openedBy.Open = false;
            bool hadFocus = host.Focused is FocusItem f && panel.Owns(f);
            panel.Hide();
            if (focusBell || hadFocus) Basics.RequestFocus(openedBy);
        }

        // ---- the rows ----------------------------------------------------------------------------------------------------

        /// <summary>OK on a title: its details in the library (the path a search hit takes); the list closes.</summary>
        public void OpenTitle(NotifyEntry e)
        {
            var id = e.LibraryId;
            if (id == null || !MediaRepo.Ready()) { host.Toast(T("notify.not_in_library", e.Title)); return; }
            Close(focusBell: false);
            if (!host.Navigate(e.Kind == Navi.Core.MediaKind.Series ? "series" : "movies")) host.Navigate(Nav.Watch);
            host.Current?.ShowItem(id);
        }

        /// <summary>OK on a problem: a login opens its setup, anything else is asked again now (the row goes once it answers).</summary>
        public void Problem(ServiceProblem p)
        {
            if (p.Kind == ProblemKind.Login && p.SetupRoute != null)
            {
                Close(focusBell: false);
                host.Open(p.SetupRoute);
                return;
            }
            Notifications.Refresh("retry");
        }

        public void Filter(NotifyFilter f) => Notifications.SetFilter(f);

        public void Clear() => Notifications.Clear();

        /// <summary>A library account's Navi profile name (the profiles read last; no network).</summary>
        static string NameOf(string account)
        {
            if (string.IsNullOrEmpty(account)) return null;
            var norm = account.Replace("-", "").ToLowerInvariant();
            return Profiles.Known.FirstOrDefault(p => p.Id.Replace("-", "").ToLowerInvariant() == norm)?.FirstName;
        }
    }
}
