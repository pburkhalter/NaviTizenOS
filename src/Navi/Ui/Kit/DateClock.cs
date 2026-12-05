using System;
using Navi.Core.Theming;
using Navi.Core.Util;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi.Kit
{
    /// <summary>
    /// The time (26 px) over the date (18 px, muted), right-aligned at its width (Android's ui/kit/DateClock.kt): the
    /// clock of Fokus's header and of the full-screen Start, in the pages' header geometry (<see cref="HeaderTool"/>'s neighbours). Its owner tells it the
    /// minute (<see cref="Update"/>); the texts go through the label budget, the date only when the day changed.
    /// </summary>
    sealed class DateClock : View, ISized
    {
        readonly Theme th;
        readonly BaselineText time, date;
        int day = -1;
        float width;

        /// <summary>The text's width changed (today's date, once a day): the tools beside it follow.</summary>
        public Action<float> WidthChanged;

        public DateClock(Theme th)
        {
            this.th = th;
            Ui.TopLeftPlaced(this);
            time = new BaselineText(th.Px(26f), th.Ink, 400, HorizontalAlignment.End);
            date = new BaselineText(th.Px(18f), th.Muted, 400, HorizontalAlignment.End);
            Add(time);
            Add(date);
        }

        public void SetSize(int w, int h) => Size2D = new Size2D(w, h);

        /// <summary>The text's width now (the time's or today's date's, the wider).</summary>
        public float TextWidth => width;

        /// <summary>Placed [w] wide: both lines end at its right edge.</summary>
        public void Laid(float w)
        {
            time.Place(w, th.Px(28f), w);
            date.Place(w, th.Px(54f), w);
        }

        /// <summary>Shows the time now; the date's text (and its width) only when the day changed.</summary>
        public void Update()
        {
            var now = Clock.Now;
            time.Set(now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture));
            if (now.DayOfYear == day) return;
            day = now.DayOfYear;
            // „Fr., 4. Dezember“: the pattern adds the abbreviation's dot, which some ICU versions already have.
            var d = Navi.Core.I18n.Format(Clock.NowMs, "format.weekday_day_month").Replace("..", ".");
            date.Set(d);
            float w = Math.Max(Basics.Measure("00:00", th.Px(26f)), Basics.Measure(d, th.Px(18f))) + th.Px(2f);
            if (w == width) return;
            width = w;
            WidthChanged?.Invoke(w);
        }
    }
}
