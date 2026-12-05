using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;
using FocusDir = Navi.Core.Navigation.FocusDirection;

namespace Navi.Pages
{
    /*
     * Profiles (owner 2026-11-29, I1, drafts i1-profile, i1-profile-pin, i1-profil-wechseln; Android's ProfilesPage.kt):
     * „Wer sieht gerade fern?“ — the profiles' circles; a PIN where one is set; the choice switches the library's account
     * and opens Start.
     */

    /// <summary>
    /// The picker as a page of its own (no header tools: the choice comes first); it replaced the accounts page „Profil“
    /// (owner 2026-11-29), whose accounts live on in Einstellungen → Dienste &amp; Zugänge („Konten und Dienste ›“).
    /// </summary>
    sealed class ProfilesScreen : StackScreen
    {
        public ProfilesScreen(IPageHost host, Theme th) : base(host, th) { Begin(new ProfilePickerPage(this)); }

        public override string Key => "profile";
        public override bool Fullscreen => true;

        /// <summary>The remote's digits type the PIN, BackSpace erases (while it is asked).</summary>
        public override bool OnKey(string key) => Top is ProfilePickerPage p && p.PinKey(key);
    }

    /// <summary>Android's top-level helpers of ProfilesPage.kt.</summary>
    static class ProfilePages
    {
        /// <summary>The name a profile shows: its name in Navi (<see cref="Profiles.DisplayName"/>), the guest's „Gast“.</summary>
        public static string NameOf(Profiles.Profile p) => p.Guest ? T("profiles.guest") : p.Name;

        /// <summary>
        /// The header's profile tool (every design's and the full-screen Start's): the active profile's initial while there
        /// are several (I1), else "" (the person glyph).
        /// </summary>
        public static string ActiveInitial()
        {
            var p = Profiles.Known;
            var active = Profiles.Active();
            var f = p.Count < 2 ? null : p.FirstOrDefault(x => x.Id == active);
            return f == null ? "" : InitialOf(f);
        }

        /// <summary>A profile's initial: the first letter of its name (the guest's „G“ of „Gast“).</summary>
        public static string InitialOf(Profiles.Profile p)
        {
            var n = NameOf(p).Trim();
            return n.Length == 0 ? "" : n.Substring(0, 1).ToUpperInvariant();
        }
    }

    /// <summary>
    /// A profile's circle (i1: 200 px): its picture, else its initial on one of three calm colours (never both: an account
    /// with a picture shows the plain circle while it loads); the name under it with a lock when it has a PIN; the rim
    /// around the circle when focused.
    /// </summary>
    sealed class ProfileAvatar : FocusItem, IHasPictures
    {
        public const float CircleR = 100f;
        /// <summary>The cell: the circle and the name under it.</summary>
        public const float Height = 270f;
        /// <summary>i1's calm colours for an initial (the last one light, with ink letters).</summary>
        static readonly uint[] Tones = { 0xFF7899BD, 0xFF34466A, 0xFFF4F6FB };
        readonly RoundImage picture;
        readonly BaselineText letter, name;
        readonly ImageView lockIcon;
        string nameS = "", initialS = "", image;
        int tone;
        bool pictured, locked;

        public ProfileAvatar(Theme th) : base(th)
        {
            FairyX = 0.85f; FairyY = 0.08f; FairyScale = 0.5f;
            picture = AddUnder(new RoundImage());
            letter = AddOver(new BaselineText(th.Px(84f), th.Light, 700, HorizontalAlignment.Center));
            name = AddOver(new BaselineText(th.Px(26f), th.Ink, 700, HorizontalAlignment.Center));
            lockIcon = AddOver(LineIcons.Picture("lock", LineIcons.Sheet, th.Ink));
            lockIcon.Hide();
        }

        float R => Th.Px(CircleR);

        protected override (float x, float y, float w, float h, float r) RimShape => (BoxX + BoxW / 2 - R, BoxY, 2 * R, 2 * R, R);

        /// <summary>[p]'s name, initial and lock on tone [toneIndex]; its picture comes through <see cref="Image"/>.</summary>
        public void Bind(Profiles.Profile p, int toneIndex)
        {
            nameS = ProfilePages.NameOf(p);
            Name = nameS;
            initialS = ProfilePages.InitialOf(p);
            locked = p.Pin;
            pictured = p.Account.Image != null;
            tone = toneIndex % Tones.Length;
            letter.Color = tone == 2 ? Th.Ink : Th.Light;
            Arrange();
        }

        /// <summary>The picture (a local file from ImageCache), null: the circle in its colour.</summary>
        public string Image { get => image; set { image = value; picture.Set(value); } }

        public void DropPictures() => Image = null;

        protected override void Sized()
        {
            Radius = R;
            Arrange();
        }

        void Arrange()
        {
            if (BoxW <= 0) return;
            float cx = BoxX + BoxW / 2;
            Basics.Frame(picture, cx - R, BoxY, 2 * R, 2 * R);
            picture.Shape((int)(2 * R), (int)(2 * R), R, Tones[tone], Tones[tone]);
            letter.Set(pictured ? "" : initialS);
            letter.Place(cx, BoxY + R + Th.Px(84f) * 0.36f, 2 * R);
            // The name centred under the circle (52 below it), the lock 12 after it; the pair centred.
            float baseLine = BoxY + 2 * R + Th.Px(52f), w = Math.Min(Basics.Measure(nameS, Th.Px(26f), 700), BoxW), lockW = locked ? Th.Px(26f) : 0f;
            float x = cx - lockW / 2;
            name.Set(Basics.Fit(nameS, Th.Px(26f), 700, BoxW));
            name.Place(x, baseLine, BoxW);
            if (locked)
            {
                LineIcons.Centre(lockIcon, LineIcons.Sheet, x + w / 2 + Th.Px(12f) + Th.Px(7f), baseLine - Th.Px(10f));
                lockIcon.Show();
            }
            else lockIcon.Hide();
        }
    }

    /// <summary>
    /// „Wer sieht gerade fern?“ (i1-profile): the title, centred (no line under it: owner 2026-11-29, Android 1d6cbf3); the
    /// profiles' circles in a row, centred, 280 apart, the active one focused first; „Konten und Dienste ›“ under them. OK: a
    /// profile with a PIN asks for it (<see cref="PinPanel"/>); then its account becomes the library's and Start opens. Back
    /// keeps the profile as it is. A name changed meanwhile (the phone page, the API's config) shows at once. Left out like
    /// Android: the draft's hint line at the bottom.
    /// </summary>
    sealed class ProfilePickerPage : StackPage
    {
        /// <summary>Design px: the title's baseline, the circles' top and the accounts row's (42 higher without the subtitle).</summary>
        const float TitleY = 300f, AvatarsY = 388f, AccountsY = 738f;
        readonly List<ProfileAvatar> cells = new List<ProfileAvatar>();
        IReadOnlyList<Profiles.Profile> shown = new Profiles.Profile[0];
        readonly StatusBlock status;
        /// <summary>The accounts and services (Einstellungen → Dienste &amp; Zugänge), under the profiles.</summary>
        readonly ListRow accounts;
        readonly PinPanel pin;

        /// <summary>
        /// [accountsRow]: „Konten und Dienste ›“ under the profiles (Klar); a design without it (Fokus: the profiles alone,
        /// the accounts in Einstellungen) hides it.
        /// </summary>
        public ProfilePickerPage(IStackHost host, bool accountsRow = true) : base(host)
        {
            Text(Th.Title, Th.Ink, 700, Px(960f), Px(TitleY), Px(1600f), text: T("profiles.title"), align: HorizontalAlignment.Center);
            status = new StatusBlock(Th);
            Add(status);
            status.Hide();
            accounts = Item(new ListRow(Th, Th.Calm) { Link = true }, Px(960f - 260f), Px(AccountsY), Px(520f), Px(76f));
            accounts.Title = T("profiles.accounts");
            accounts.Ok = () => Act.Kit.OpenServices(Act);
            if (!accountsRow) { accounts.Hide(); accounts.CanFocus = false; }
            pin = new PinPanel(Th);
            Add(pin);
            PluginRegistry.Config?.OnChange(this, NamesChanged);
        }

        /// <summary>A name changed (the phone page, the API's config, the server's preferences): the circles say it at once.</summary>
        void NamesChanged()
        {
            if (!IsShown || shown.Count == 0 || status.Visibility) return;
            var names = Profiles.RefreshNames();
            if (!names.Select(p => p.Id).SequenceEqual(shown.Select(p => p.Id)) || names.Select(p => p.Name).SequenceEqual(shown.Select(p => p.Name))) return;
            shown = names;
            for (int i = 0; i < names.Count && i < cells.Count; i++)
            {
                cells[i].Payload = names[i];
                cells[i].Bind(names[i], names[i].Guest ? 2 : i % 2);
            }
        }

        public override string Art => Th.Pages.TryGetValue("profile", out var a) || Th.Pages.TryGetValue("settings", out a) ? a : null;

        public override IFocusItem DefaultFocus()
        {
            if (pin.IsOpen) return pin.First;
            var active = Profiles.Active();
            int i = Math.Max(0, shown.ToList().FindIndex(p => p.Id == active));
            if (i < cells.Count && i < shown.Count && cells[i].Visibility) return cells[i];
            return status.Visibility ? status.Primary : accounts.CanFocus ? (IFocusItem)accounts : null;
        }

        /// <summary>
        /// The profiles last read bind at once, so the rim lands on the active profile when the picker shows; the list asked
        /// anew follows (a new PIN, another account).
        /// </summary>
        public override void OnShown()
        {
            if (Profiles.Known.Count > 0) Bind(Profiles.Known);
            Profiles.List(list =>
            {
                if (!HasBody()) return;
                if (list == null)
                {
                    var lib = MediaRepo.Status();
                    status.Bind(T("error.hero"), T("status.unreachable", lib?.Name ?? ""), MediaRepo.LastError ?? T("status.unreachable_text"),
                        T("common.again"), OnShown);
                    status.Show();
                    foreach (var c in cells) c.Hide();
                    if (IsShown && !Mine(Act.Focused)) RequestFocus(status.Primary);
                    return;
                }
                status.Hide();
                Bind(list);
                // Nothing of the picker focused yet (the start's parking spot, the header's tool): the active profile.
                var f = Act.Focused;
                if (IsShown && !pin.IsOpen && (!Mine(f) || f == accounts && list.Count > 0)) RequestFocus(DefaultFocus());
            });
        }

        /// <summary>Built ahead (Tizen): the circles a household usually has, hidden, so the first showing only binds them.</summary>
        public override bool GrowAhead()
        {
            if (cells.Count >= Math.Max(AheadCells, Profiles.Known.Count)) return false;
            NewCell().Hide();
            return true;
        }

        /// <summary>The circles made ahead: two to four profiles are the usual household.</summary>
        const int AheadCells = 4;

        ProfileAvatar NewCell()
        {
            var a = Item(new ProfileAvatar(Th), 0, Px(AvatarsY), Px(260f), Px(ProfileAvatar.Height));
            a.Ok = () => { if (a.Payload is Profiles.Profile chosen) Chosen(chosen, a); };
            cells.Add(a);
            return a;
        }

        bool Mine(IFocusItem f) => f != null && (f == accounts || f == status.Primary || f is ProfileAvatar a && cells.Contains(a) || pin.Owns(f));

        void Bind(IReadOnlyList<Profiles.Profile> list)
        {
            shown = list;
            float step = Px(280f), x0 = Px(960f) - (list.Count - 1) * step / 2;
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                var c = i < cells.Count ? cells[i] : NewCell();
                Move(c, x0 + i * step - Px(130f), Px(AvatarsY));
                c.Show();
                c.Payload = p;
                c.Bind(p, p.Guest ? 2 : i % 2);
                c.LoadPicture(p.Account.Image, (int)Px(200f), (int)Px(200f), file => c.Image = file);
            }
            for (int i = list.Count; i < cells.Count; i++) cells[i].Hide();
        }

        /// <summary>The pictures come back (no recycling view).</summary>
        protected override void ReloadPictures()
        {
            foreach (var c in cells)
                if (c.Payload is Profiles.Profile p && c.Visibility) c.LoadPicture(p.Account.Image, (int)Px(200f), (int)Px(200f), file => c.Image = file);
        }

        void Chosen(Profiles.Profile p, ProfileAvatar from)
        {
            if (p.Pin) pin.Open(p, () => Use(p), () => RequestFocus(from));
            else Use(p);
        }

        void Use(Profiles.Profile p) => Profiles.Use(p.Id, ok =>
        {
            if (!ok) { Act.Say(T("profiles.failed"), 4); return; }
            Profiles.AskDue = false;
            Act.GoHome();
        });

        /// <summary>A digit or BackSpace while the PIN is asked.</summary>
        internal bool PinKey(string k)
        {
            if (!pin.IsOpen) return false;
            if (k.Length == 1 && k[0] >= '0' && k[0] <= '9') { pin.Press(k); return true; }
            if (k == "BackSpace") { pin.Press(PinPanel.Erase); return true; }
            return false;
        }

        /// <summary>Back: the PIN closes; else the picker goes and the profile stays.</summary>
        public override bool Dismiss()
        {
            if (pin.IsOpen) { pin.Close(); return true; }
            Profiles.AskDue = false;
            return false;
        }
    }

    /// <summary>
    /// The PIN (i1-profile-pin; Android's PinSheet): over the dimmed picker, centred, 560 × 640: the profile's circle small,
    /// its name and „PIN eingeben“, four dots and the keypad (1–9, ⌫, 0, OK); the remote's digits type too. Four digits are
    /// checked at once; a wrong PIN says so and clears. The focus stays on the keypad; Back closes it.
    /// </summary>
    sealed class PinPanel : FixedLayer, IFocusMover
    {
        public const string Erase = "⌫";
        const float W = 560f, H = 640f;
        static readonly string[] Labels = { "1", "2", "3", "4", "5", "6", "7", "8", "9", Erase, "0", "OK" };
        readonly Theme th;
        readonly View dim;
        readonly FixedLayer box = new FixedLayer();
        readonly ImageView[] dots = new ImageView[4];
        readonly BaselineText avatarLetter, nameText, line;
        readonly List<KeyButton> keys = new List<KeyButton>();
        Profiles.Profile profile;
        Action ok, closed;
        string digits = "";

        public PinPanel(Theme th)
        {
            this.th = th;
            dim = Basics.Box(Ui.W, Ui.H);
            dim.BackgroundColor = Colors.C(th.Dim);
            Add(dim);
            Add(box);
            box.Position2D = new Position2D((int)((Ui.W - th.Px(W)) / 2), (int)((Ui.H - th.Px(H)) / 2));
            Basics.Tint(box.Put(Basics.NinePatch(Basics.Fill(th.PanelRadius)), 0, 0, th.Px(W), th.Px(H)), th.Sheet);
            Basics.Tint(box.Put(Basics.NinePatch(Basics.Fill(th.Px(40f))), th.Px(36f), th.Px(36f), th.Px(80f), th.Px(80f)), 0xFF34466A);
            avatarLetter = box.Text(th.Px(32f), th.Light, 700, th.Px(76f), th.Px(76f) + th.Px(32f) * 0.36f, th.Px(80f), align: HorizontalAlignment.Center);
            nameText = box.Text(th.Px(30f), th.Ink, 700, th.Px(136f), th.Px(70f), th.Px(380f));
            line = box.Text(th.Body, th.Ink, 400, th.Px(136f), th.Px(104f), th.Px(380f));
            for (int i = 0; i < 4; i++)
                dots[i] = box.Put(Basics.NinePatch(Basics.Fill(th.Px(10f))), th.Px(W / 2 - 72f + i * 48f - 10f), th.Px(172f - 10f), th.Px(20f), th.Px(20f));
            for (int i = 0; i < Labels.Length; i++)
            {
                var l = Labels[i];
                var k = box.Item(new KeyButton(th, l == Erase ? "" : l, th.Calm, th.FocusFill, th.BodyLarge, th.KeyRadius, backspace: l == Erase),
                    th.Px(72f + i % 3 * 144f), th.Px(222f + i / 3 * 92f), th.Px(128f), th.Px(76f));
                k.Ok = () => Press(l);
                keys.Add(k);
            }
            Hide();
        }

        public bool IsOpen => Visibility;

        /// <summary>The first focus when it opens: „5“, the keypad's middle.</summary>
        public IFocusItem First => keys[4];

        /// <summary>Asks [p]'s PIN: [onOk] once it is right, [onClose] when Back closes it.</summary>
        public void Open(Profiles.Profile p, Action onOk, Action onClose)
        {
            profile = p;
            ok = onOk;
            closed = onClose;
            digits = "";
            avatarLetter.Set(ProfilePages.InitialOf(p));
            nameText.Set(ProfilePages.NameOf(p));
            line.Set(T("profiles.pin"));
            ShowDots();
            Show();
            RaiseToTop();
            Basics.FocusHost?.RequestFocus(First);
        }

        public void Close()
        {
            if (!IsOpen) return;
            Hide();
            var c = closed;
            closed = null;
            ok = null;
            c?.Invoke();
        }

        public void Press(string k)
        {
            if (!IsOpen) return;
            if (k == Erase) { if (digits.Length > 0) digits = digits.Substring(0, digits.Length - 1); }
            else if (k == "OK") { if (digits.Length == 4) { Check(); return; } }
            else if (digits.Length < 4) digits += k;
            line.Set(T("profiles.pin"));
            ShowDots();
            if (k != "OK" && k != Erase && digits.Length == 4) Check();
        }

        void Check()
        {
            if (Profiles.PinOk(profile.Id, digits))
            {
                var run = ok;
                closed = null;
                ok = null;
                Hide();
                run?.Invoke();
                return;
            }
            digits = "";
            line.Set(T("profiles.pin_wrong"));
            ShowDots();
        }

        void ShowDots()
        {
            for (int i = 0; i < dots.Length; i++) Basics.Tint(dots[i], i < digits.Length ? th.Ink : 0x40101D39);
        }

        /// <summary>The keypad's grid: the focus never leaves it.</summary>
        public IFocusItem Move(IFocusItem focused, FocusDir dir)
        {
            int i = keys.IndexOf(focused as KeyButton);
            if (i < 0) return null;
            int col = i % 3, row = i / 3;
            switch (dir)
            {
                case FocusDir.Left: col = Math.Max(0, col - 1); break;
                case FocusDir.Right: col = Math.Min(2, col + 1); break;
                case FocusDir.Up: row = Math.Max(0, row - 1); break;
                case FocusDir.Down: row = Math.Min(3, row + 1); break;
            }
            return keys[row * 3 + col];
        }

        public bool Owns(IFocusItem item) => item is KeyButton k && keys.Contains(k);
    }
}
