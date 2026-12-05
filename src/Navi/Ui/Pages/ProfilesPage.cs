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
        bool pictured, locked, adding;
        /// <summary>„Profil hinzufügen“'s plus (made by <see cref="BindAdd"/>).</summary>
        ImageView plusH, plusV;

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
            nameS = ProfileNames.NameOf(p);
            Name = nameS;
            initialS = ProfileNames.InitialOf(p);
            locked = p.Pin;
            pictured = p.Account.Image != null;
            tone = toneIndex % Tones.Length;
            letter.Color = tone == 2 ? Th.Ink : Th.Light;
            Arrange();
        }

        /// <summary>
        /// „Profil hinzufügen“ (owner 2026-12-05, Android 46dd7b4): a calm circle with a plus (6 px strokes, arms of 34) instead
        /// of a profile's face, [label] under it.
        /// </summary>
        public void BindAdd(string label)
        {
            adding = true;
            nameS = label;
            Name = label;
            initialS = "";
            locked = false;
            pictured = false;
            if (plusH == null)
            {
                plusH = AddOver(Basics.NinePatch(Basics.Fill(Th.Px(3f))));
                plusV = AddOver(Basics.NinePatch(Basics.Fill(Th.Px(3f))));
                Basics.Tint(plusH, Th.Ink);
                Basics.Tint(plusV, Th.Ink);
            }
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
            uint fill = adding ? Th.Calm : Tones[tone];
            picture.Shape((int)(2 * R), (int)(2 * R), R, fill, fill);
            if (adding)
            {
                float arm = Th.Px(34f), stroke = Th.Px(6f);
                Basics.Frame(plusH, cx - arm - stroke / 2, BoxY + R - stroke / 2, 2 * arm + stroke, stroke);
                Basics.Frame(plusV, cx - stroke / 2, BoxY + R - arm - stroke / 2, stroke, 2 * arm + stroke);
            }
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
        /// <summary>„Profil hinzufügen“ after the profiles (owner 2026-12-05), while the library can add accounts; built ahead.</summary>
        ProfileAvatar add;
        /// <summary>The sheet <see cref="add"/> opens, built ahead in an idle step after the circles and kept.</summary>
        ProfileAddSheet adder;
        readonly Func<ProfileAddSheet.Look> addLook;
        bool adderOpen;
        /// <summary>The account to focus once the list shows it (one just added).</summary>
        string focusNext;

        /// <summary>
        /// [accountsRow]: „Konten und Dienste ›“ under the profiles (Klar); a design without it (Fokus: the profiles alone,
        /// the accounts in Einstellungen) hides it. [addLook]: the design's „Profil hinzufügen“ sheet (default Klar's).
        /// </summary>
        public ProfilePickerPage(IStackHost host, bool accountsRow = true, Func<ProfileAddSheet.Look> addLook = null) : base(host)
        {
            this.addLook = addLook ?? (() => ClearProfileAdd.Look(Th));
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

        /// <summary>
        /// A name changed (the phone page, the API's config, the server's preferences): the circles say it at once. An account
        /// added or signed out on the phone page (its name lands in the library's settings) makes the list follow (Android
        /// 46dd7b4); while the add sheet is open, its flow notices the phone's account itself.
        /// </summary>
        void NamesChanged()
        {
            if (!IsShown || shown.Count == 0 || status.Visibility) return;
            if (!adderOpen) Reload(null);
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
            if (adderOpen) return adder.First();
            var active = Profiles.Active();
            int i = Math.Max(0, shown.ToList().FindIndex(p => p.Id == active));
            if (i < cells.Count && i < shown.Count && cells[i].Visibility) return cells[i];
            if (status.Visibility) return status.Primary;
            if (add != null && add.Visibility) return add;
            return accounts.CanFocus ? (IFocusItem)accounts : null;
        }

        /// <summary>Down from a header (Fokus's: the picker opened from its profile tool keeps the focus there): the active profile.</summary>
        public override IFocusItem HeaderDown() => DefaultFocus();

        /// <summary>
        /// The profiles last read bind at once, so the rim lands on the active profile when the picker shows; the list asked
        /// anew follows (a new PIN, another account).
        /// </summary>
        public override void OnShown()
        {
            if (Profiles.Known.Count > 0) Bind(Profiles.Known);
            Reload(null, justShown: true);
        }

        /// <summary>
        /// Asks the list anew (the secrets read from disk: an account the service added) and binds it when it changed;
        /// [focus]: the account to focus once it is there (one just added), else the focus goes to the active profile only
        /// when nothing of the picker has it yet ([justShown]: the picker just showed, so a focus left on „Profil hinzufügen“ or
        /// the accounts row from the last time goes to the active profile too, as in Android's picker made anew).
        /// </summary>
        void Reload(string focus, bool justShown = false)
        {
            if (focus != null) focusNext = focus;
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
                    add?.Hide();
                    if (IsShown && !Mine(Act.Focused)) RequestFocus(status.Primary);
                    return;
                }
                bool same = !status.Visibility && list.Count == shown.Count && (add?.Visibility ?? false) == Adds
                    && list.Select(Key).SequenceEqual(shown.Select(Key));
                status.Hide();
                if (!same) Bind(list);
                var next = focusNext == null ? -1 : list.ToList().FindIndex(p => p.Id == focusNext);
                if (next >= 0 && next < cells.Count)
                {
                    focusNext = null;
                    if (IsShown && !adderOpen && !pin.IsOpen) RequestFocus(cells[next]);
                    return;
                }
                // Nothing of the picker focused yet (the start's parking spot, the header's tool): the active profile.
                var f = Act.Focused;
                if (IsShown && justShown && !pin.IsOpen && !adderOpen && (!Mine(f) || (f == accounts || f == add) && list.Count > 0)) RequestFocus(DefaultFocus());
            }, fresh: true);
        }

        static string Key(Profiles.Profile p) => p.Id + "|" + p.Name + "|" + p.Pin + "|" + p.Guest + "|" + p.Account.Image;

        /// <summary>The library can add accounts (the tile shows). Cheap.</summary>
        static bool Adds => MediaRepo.Library()?.AddsAccounts == true;

        /// <summary>
        /// Built ahead (Tizen): the circles a household usually has, hidden, so the first showing only binds them; then, while
        /// the library adds accounts, „Profil hinzufügen“'s tile and its sheet (a step each: nothing made in the key's frame).
        /// </summary>
        public override bool GrowAhead()
        {
            if (cells.Count < Math.Max(AheadCells, Profiles.Known.Count)) { NewCell().Hide(); return true; }
            if (!Adds) return false;
            if (add == null) { NewAdd().Hide(); return true; }
            if (adder == null) { NewAdder(); return true; }
            return false;
        }

        ProfileAvatar NewAdd()
        {
            add = Item(new ProfileAvatar(Th), 0, Px(AvatarsY), Px(260f), Px(ProfileAvatar.Height));
            add.BindAdd(T("profiles.add.tile"));
            add.Ok = OpenAdd;
            add.Keys = RowEnd(add);
            add.PrepareLook();
            return add;
        }

        ProfileAddSheet NewAdder()
        {
            adder = new ProfileAddSheet(Th, addLook(), () => CloseAdd(focus: true), Added);
            Add(adder);
            adder.PrepareLooks();
            return adder;
        }

        void OpenAdd()
        {
            var s = adder ?? NewAdder();
            s.Start(MediaRepo.Library());
            adderOpen = true;
            s.From = add;
            s.Show();
            s.RaiseToTop();
            RequestFocus(s.First());
        }

        /// <summary>The sheet closes (Back, „Schliessen“): its flow ends; [focus]: back on the tile.</summary>
        void CloseAdd(bool focus)
        {
            if (!adderOpen) return;
            adderOpen = false;
            adder.Stop();
            adder.Hide();
            if (focus && add != null && add.Visibility) RequestFocus(add);
        }

        /// <summary>An account was added (or renewed) either way: the sheet closes and the picker focuses it once listed.</summary>
        void Added(string id)
        {
            CloseAdd(focus: false);
            Reload(id);
        }

        public override void OnHidden() => CloseAdd(focus: false);

        /// <summary>The circles made ahead: two to four profiles are the usual household.</summary>
        const int AheadCells = 4;

        ProfileAvatar NewCell()
        {
            var a = Item(new ProfileAvatar(Th), 0, Px(AvatarsY), Px(260f), Px(ProfileAvatar.Height));
            a.Ok = () => { if (a.Payload is Profiles.Profile chosen) Chosen(chosen, a); };
            a.Keys = RowEnd(a);
            cells.Add(a);
            return a;
        }

        /// <summary>
        /// Right on the row's last tile („Profil hinzufügen“, else the last profile) stays, like a row's last card: the
        /// geometric search would leave for Fokus's header tools.
        /// </summary>
        Func<string, bool> RowEnd(ProfileAvatar tile) => key => key == "Right" && tile == LastTile();

        ProfileAvatar LastTile()
        {
            if (add != null && add.Visibility) return add;
            int n = Math.Min(shown.Count, cells.Count);
            return n > 0 ? cells[n - 1] : null;
        }

        bool Mine(IFocusItem f) => f != null && (f == accounts || f == status.Primary || f is ProfileAvatar a && (cells.Contains(a) || a == add)
            || pin.Owns(f) || adder != null && adder.Owns(f));

        void Bind(IReadOnlyList<Profiles.Profile> list)
        {
            shown = list;
            // The add tile is the row's last cell (owner 2026-12-05) and centres with the profiles.
            bool adds = Adds;
            int n = list.Count + (adds ? 1 : 0);
            float step = Px(280f), x0 = Px(960f) - (n - 1) * step / 2;
            if (adds)
            {
                var a = add ?? NewAdd();
                Move(a, x0 + list.Count * step - Px(130f), Px(AvatarsY));
                a.Show();
                a.CanFocus = true;
            }
            else if (add != null) { add.Hide(); add.CanFocus = false; }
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
            if (adderOpen) { CloseAdd(focus: true); return true; }
            Profiles.AskDue = false;
            return false;
        }
    }

    /// <summary>Klar's „Profil hinzufügen“ (<see cref="ProfileAddSheet"/>; Android's clearProfileAdd): the design's type and its pill buttons, „Neuer Code“ the primary one.</summary>
    static class ClearProfileAdd
    {
        public static ProfileAddSheet.Look Look(Theme th) => new ProfileAddSheet.Look
        {
            Title = th.DisplaySmall, Head = th.BodyLarge, Body = th.Body, Caption = th.Caption, Code = th.Px(84f), TitleY = 97f,
            ButtonH = th.ButtonHeight,
            Button = (label, primary) =>
            {
                var b = new TextButton(th, label, primary);
                return (b, b.WidthFor());
            },
        };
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
            avatarLetter.Set(ProfileNames.InitialOf(p));
            nameText.Set(ProfileNames.NameOf(p));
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
