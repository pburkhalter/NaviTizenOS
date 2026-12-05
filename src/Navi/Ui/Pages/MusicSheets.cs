using System;
using System.Collections.Generic;
using System.Linq;
using Navi.Core;
using Navi.Core.Content;
using Navi.Core.Theming;
using Navi.Core.Util;
using Navi.Kit;
using Navi.Stack;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using static Navi.Text;

namespace Navi.Pages
{
    /// <summary>
    /// The output's volume (Android's VolumeSheet, 96f3733): „Lautstärke“ and „↑ 35 % ↓“ in a small centred sheet; Up/Down
    /// step it (steps of 5; a group sets every member, <see cref="SpeakerVolume"/>), OK closes it.
    /// </summary>
    sealed class VolumeSheet : CentredSheet
    {
        readonly ChoicePill control;

        public VolumeSheet(Theme th, Action close, Action<bool> step) : base(th)
        {
            Place(th.Px(352f), th.Px(196f));
            Box.Text(th.Section, th.Ink, 700, th.Px(36f), th.Px(58f), W - th.Px(72f), text: T("music.volume"));
            control = Own(new ChoicePill(th, "", th.Primary, th.Calm), th.Px(36f), th.Px(92f), W - th.Px(72f), th.ButtonHeight);
            control.Chosen = true;
            control.Ok = close;
            control.Keys = k =>
            {
                if (k != "Up" && k != "Down") return false;
                step(k == "Up");
                return true;
            };
        }

        /// <summary>The output it changes (closed when another one plays).</summary>
        public string Key { get; private set; }

        public void Open(string key, int level)
        {
            Key = key;
            Bind(level);
        }

        public void Bind(int level)
        {
            control.Label = "↑   " + T("format.percent", level) + "   ↓";
            control.Name = T("music.volume") + " " + T("format.percent", level);
        }

        public override IFocusItem First() => control;
    }
}
