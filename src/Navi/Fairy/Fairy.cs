using System;
using System.Collections.Generic;
using System.Diagnostics;
using Navi.Core.Theming;
using Navi.Kit;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;

namespace Navi
{
    /// <summary>
    /// The fairy (Android's FairyLayer): a glowing light with four wings and a trail of sparkles, flying to whatever has
    /// the focus. Every part is a retained sprite (one ImageView whose picture is uploaded once; a frame only changes
    /// position, scale, rotation and opacity through <see cref="Sprite"/>), a critically damped spring (SmoothDamp) to
    /// the target, an arc on long flights, wander from incommensurate sines (never visibly repeats), occasional hops,
    /// tilt from velocity, a wing beat with foreshortening and trailing ghost wings, and a fixed pool of sparkles
    /// (struct of arrays, no allocation per frame).
    /// Idle: after <see cref="BoredMs"/> without input she does a trick every few seconds; after <see cref="AwayMs"/> she
    /// shrinks where she is, flashes like a shooting star and is gone; her frames stop. Any key brings her back, flying in from the side.
    /// While Start loads (<see cref="Held"/>) she waits outside the picture with her frames stopped, so they never compete
    /// with the first cards; then she flies in from the side. Her frames come from <see cref="FairyLoop"/>
    /// (Android's choreographer callbacks): 50 fps only while she really moves (<see cref="Fast"/>), else 25.
    /// Fee zeigen off (<see cref="FairyOn"/>): nothing is shown or stepped; her sprites are made the first time she is
    /// wanted (Android bakes them then; here they are tools/assets/specs/fairy.py's PNGs). UI thread.
    /// </summary>
    sealed class Fairy
    {
        /// <summary>Android's BORED_MS and AWAY_MS (config fairy.boredAfter / fairy.awayAfter).</summary>
        public const long BoredDefault = 60_000, AwayDefault = 120_000;
        /// <summary>Her size when she vanishes.</summary>
        const float ExitScale = 0.12f;
        /// <summary>Durations of the tricks: loop, figure eight, spiral, pirouette, into the distance.</summary>
        static readonly float[] TrickDur = { 1.5f, 2.4f, 2.0f, 1.1f, 2.6f };
        const float D = Ui.Density;
        // The pool caps the trail's density in flight (Android: 40; the Q60R's frame numbers in CLAUDE.md are with 28).
        const int N = 28;
        // DALi's Renderer blending: Dali::BlendMode (OFF 0, AUTO 1, ON 2) and Dali::BlendFactor, whose values are GL's
        // (GL_SRC_ALPHA 0x0302 …; the Frame reads its blend equation back as GL_FUNC_ADD, 0x8006). Not 4 and 5: Tizen 5
        // ignored those, Tizen 8 took them as ZERO and the halo replaced what was behind it (a dark square, 2026-11-27).
        const int BlendAuto = 1, BlendOn = 2, Zero = 0, One = 1, SrcAlpha = 0x0302, OneMinusSrcAlpha = 0x0303;

        /// <summary>Her hover point without a focus: in the sky right of the greeting, like the mockup (495 / 235 dp).</summary>
        public static readonly (float x, float y, float scale) Home = (495f * D, 235f * D, 1f);

        static readonly Stopwatch clock = Stopwatch.StartNew();
        static long Now => clock.ElapsedMilliseconds;

        /// <summary>Her frame loop (it sets itself here): <see cref="Wake"/> runs it.</summary>
        internal FairyLoop Loop;

        /// <summary>Her parts: one view in her layer, hidden while she is off or covered (the player).</summary>
        readonly View root;
        readonly List<ImageView> views = new List<ImageView>();
        Sprite halo, core;
        // 0..3: wings, 4..7: "ghost" wings a little behind in phase (motion blur: reads as a fast flutter without more frames).
        Sprite[] wings, sparks;
        bool attached, on, covered, bright, blendNoted;

        /// <summary>1 = lively, lower = calmer (less wander and fewer sparkles; Einstellungen → Aussehen → Bewegung).</summary>
        public float Liveliness = 1f;
        /// <summary>Idle times (config fairy.boredAfter / fairy.awayAfter): tricks, then leaving.</summary>
        public long BoredMs = BoredDefault, AwayMs = AwayDefault;
        /// <summary>Events for sounds: "fairy_out" (vanished), "fairy_in" (back after being gone).</summary>
        public Action<string> OnEvent;

        // Particles, struct of arrays.
        readonly float[] pX = new float[N], pY = new float[N], pVX = new float[N], pVY = new float[N];
        readonly float[] pLife = new float[N], pMax = new float[N], pSize = new float[N], pTw = new float[N], pTwF = new float[N];
        readonly bool[] pAlive = new bool[N];
        int pNext, aliveCount;

        // Motion state (pixels, seconds). She starts outside the picture and flies in.
        float x = Ui.W + 140f * D, y = -110f * D, vx, vy, scale = 1f, tilt, wingPhase, time, energy = 1f, wanderGain = 1f;
        float emitAcc, flightDist = 1f, lastAx = float.NaN, lastAy = float.NaN, hopX, hopY, hopTimer = 4f;
        bool flying, moving;
        uint rng = 0x2545F491;

        // Bored: one trick at a time (kind, elapsed, duration) and a pause until the next one.
        int trickKind = -1, trickNext;
        float trickT, trickDur, trickPause = 3f, trickOX, trickOY, trickS = 1f;

        // Leaving: she shrinks where she is, rising a little, a flash like a shooting star, gone until the next key.
        float exitT, exitAtX, exitAtY;
        bool exiting, quickExit, isBehind;
        /// <summary>1 = drawn, 0 = gone (all parts transparent; the sparkles live on).</summary>
        float vis = 1f;

        long lastInput = Now;
        float dashTimer, dashX, dashY;

        public Fairy(Layer layer)
        {
            root = new View();
            Ui.TopLeftPlaced(root);
            root.Hide();
            layer.Add(root);
        }

        public bool Gone { get; private set; }

        /// <summary>
        /// Start is still loading (Android's FairyLayer.held; owner 2026-11-28: she lagged while the cards came in): she is
        /// gone, her frames do not run and nothing brings her (keys, the focus, a dash wait). Released, she flies in from
        /// the side to where she belongs.
        /// </summary>
        public bool Held
        {
            get => held;
            set
            {
                if (value == held) return;
                held = value;
                if (!value) { Wake(); return; }
                Loop?.Stop();
                Gone = true;
                exiting = false;
                quickExit = false;
                vis = 0f;
                if (attached) ApplyPose(0f);
            }
        }
        bool held;

        /// <summary>
        /// Shown (Einstellungen → Aussehen → Fee zeigen): the first switch-on makes her sprites;
        /// off hides her and stops her frames (no fairy sounds then either: her events come from her frames).
        /// </summary>
        public bool FairyOn
        {
            get => on;
            set
            {
                if (value == on) return;
                on = value;
                if (value) { Attach(); Wake(); }
                else Loop?.Stop();
                ShowRoot();
            }
        }

        /// <summary>The player covers the screen: she is hidden meanwhile (her frames rest, <see cref="FairyLoop.Hold"/>).</summary>
        public bool Covered
        {
            set { covered = value; ShowRoot(); }
        }

        void ShowRoot()
        {
            if (on && !covered) root.Show(); else root.Hide();
        }

        /// <summary>Her sprites exist (the loop runs only then).</summary>
        public bool Attached => attached;

        /// <summary>She moves at the full frame rate (a flight, a dash, a trick, leaving): work that can wait should.</summary>
        public bool Fast => moving || exiting || dashTimer > 0f || trickKind >= 0;

        /// <summary>Gone, no sparkle left and the bubble faded: her frames may stop.</summary>
        public bool Done => Gone && aliveCount == 0 && bubbleA < 0.01f;

        /// <summary>
        /// Bright background (the design's light pages): additive blending would burn her into a white blob, so she is
        /// drawn normally there. Switching writes each sprite's blending once; frames cost the same either way.
        /// </summary>
        public bool BrightBackdrop
        {
            get => bright;
            set
            {
                if (value == bright) return;
                bright = value;
                blendNoted = false;
                foreach (var v in views) Blend(v);
            }
        }

        // ---- control -----------------------------------------------------------------------------------------------

        /// <summary>Any user input: the idle time starts again and her frames run (she comes back if she left).</summary>
        public void Wake()
        {
            lastInput = Now;
            // Someone is watching again: a quiet exit still pending (Leave) must not wait for the next idle exit.
            quickExit = false;
            if (held || !on || !attached) return;
            Loop?.Run();
        }

        /// <summary>Fly out of the picture now (the TV switched to another input): nobody is watching, so no flash.</summary>
        public void Leave()
        {
            lastInput = Now - AwayMs;
            quickExit = true;
        }

        /// <summary>OK on a card: she dashes into it with a burst of sparkles (covers the app start's latency).</summary>
        public void Dash(float cx, float cy)
        {
            if (held || !on || !attached) return;
            dashX = cx;
            dashY = cy;
            dashTimer = 0.45f;
            Burst(cx, cy, 18, 1f);
            Wake();
        }

        /// <summary>A ring of [count] sparkles flying outwards from (cx, cy).</summary>
        void Burst(float cx, float cy, int count, float size)
        {
            for (int i = 0; i < count; i++)
            {
                float a = i / (float)count * 2f * (float)Math.PI + Rnd() * 0.3f;
                float sp = (110f + Rnd() * 160f) * D * size;
                Spawn(cx + Cos(a) * 6f * D, cy + Sin(a) * 6f * D, Cos(a) * sp, Sin(a) * sp, (0.5f + Rnd() * 0.5f) * size, 0.6f + Rnd() * 0.6f);
            }
        }

        // ---- the sprites ---------------------------------------------------------------------------------------------

        /// <summary>Makes her sprites below the bubble (once, the first time she is shown).</summary>
        void Attach()
        {
            if (attached) return;
            attached = true;
            // Draw order: sparkles behind, then halo, wings (the ghosts first), the bright core, the bubble on top.
            sparks = new Sprite[N];
            for (int i = 0; i < N; i++)
            {
                sparks[i] = i % 4 == 0 ? MakeSprite("images/star.png", 36, 36, 0.5f, 0.5f) : MakeSprite("images/dot.png", 20, 20, 0.5f, 0.5f);
                Park(sparks[i]);
            }
            halo = MakeSprite("images/halo.png", 342, 342, 0.5f, 0.5f);
            wings = new Sprite[8];
            for (int i = 0; i < 4; i++) wings[4 + i] = Wing(i, soft: true);
            for (int i = 0; i < 4; i++) wings[i] = Wing(i, soft: false);
            core = MakeSprite("images/core.png", 168, 168, 0.5f, 0.5f);
            MakeBubble();
            ApplyPose(0f);
        }

        Sprite Wing(int i, bool soft)
        {
            bool upper = i < 2;
            string name = (upper ? "images/wing_upper" : "images/wing_lower") + (soft ? "_soft" : "") + ".png";
            // Root of the wing (pivot) inside the bitmap: margin 6 dp + half the width, bottom minus margin.
            return upper ? MakeSprite(name, 84, 216, 42f / 84f, 204f / 216f) : MakeSprite(name, 56, 116, 28f / 56f, 104f / 116f);
        }

        Sprite MakeSprite(string res, int w, int h, float px, float py)
        {
            var v = new ImageView(Ui.Res(res))
            {
                Size2D = new Size2D(w, h),
                ParentOrigin = ParentOrigin.TopLeft,
                PivotPoint = new Position(px, py, 0.5f),
                PositionUsesPivotPoint = true,
            };
            // DALi adds the picture's renderer once it is loaded: its blending is set then.
            v.ResourceReady += (s, e) => Ui.Safe("fairy sprite ready", () => Blend(v));
            root.Add(v);
            views.Add(v);
            return new Sprite(v);
        }

        /// <summary>
        /// Android draws the sprites with BlendMode.PLUS (they brighten whatever is behind them, overlaps add up), normally
        /// on a bright backdrop. DALi: the picture's renderer gets the blend factors; a premultiplied picture's colour
        /// carries its alpha already. Normal is DALi's own blending of a picture (AUTO, source over destination: what an
        /// untouched renderer has), additive adds the colour and leaves the destination's alpha as it is (the window
        /// stays opaque where the page is). Until its picture is loaded a view has no renderer: ResourceReady comes back
        /// here. The renderer comes through <see cref="Renderers.At"/> (API 5 hands out none DALi made: the Q60R threw here
        /// and drew her normally). Noted once per switch (/diag): the mode, whether API 5's way was taken, and a factor the
        /// TV did not take.
        /// </summary>
        void Blend(ImageView v)
        {
            try
            {
                using (var r = Renderers.At(v, 0, out bool api5))
                {
                    if (r == null) return;
                    bool pm = r.BlendPreMultipliedAlpha;
                    int src = pm ? One : SrcAlpha, dest = bright ? OneMinusSrcAlpha : One;
                    int srcA = bright ? One : Zero, destA = bright ? OneMinusSrcAlpha : One;
                    r.BlendMode = bright ? BlendAuto : BlendOn;
                    r.BlendFactorSrcRgb = src;
                    r.BlendFactorDestRgb = dest;
                    r.BlendFactorSrcAlpha = srcA;
                    r.BlendFactorDestAlpha = destA;
                    if (blendNoted) return;
                    blendNoted = true;
                    bool taken = r.BlendFactorSrcRgb == src && r.BlendFactorDestRgb == dest && r.BlendFactorSrcAlpha == srcA && r.BlendFactorDestAlpha == destA;
                    Diag.Note("fairy: " + (bright ? "normal" : "additive") + " blending (premultiplied " + pm + (api5 ? ", API 5 renderer" : "") + ")"
                              + (taken ? "" : ", not taken: " + r.BlendFactorSrcRgb + "," + r.BlendFactorDestRgb + "," + r.BlendFactorSrcAlpha + "," + r.BlendFactorDestAlpha));
                }
            }
            catch (Exception e)
            {
                if (blendNoted) return;
                blendNoted = true;
                Diag.Note("fairy: blending " + e.GetType().Name + " " + (e.InnerException ?? e).Message);
            }
        }

        /// <summary>Dead sparkle: invisible and outside the screen.</summary>
        static void Park(Sprite v) => v.Place(-400f * D, -400f * D, 1f, 1f, 0f, 0f);

        // ---- the speech bubble -------------------------------------------------------------------------------------

        // Android's Bubble: 17 sp medium white on a dark card (0xE0121630, a 1.2 dp light rim, 16 dp corners: bubble.9.png),
        // at most 360 dp wide and three lines (the last ellipsized), 14 dp padding. Its StaticLayout reaches from Roboto's
        // top (−36 px at 34 px) to its bottom (10 px), lines 41 px apart (FontMetricsInt: ascent −32, descent 9).
        const float BubbleText = 34f, BubblePad = 28f, BubbleMaxW = 720f, BubbleTop = 36f, BubbleBottom = 10f, BubbleLine = 41f;
        const int BubbleLines = 3;
        View bubble;
        ImageView bubbleBg;
        TextLabel bubbleText;
        Sprite bubbleSprite;
        float bubbleA, bubbleW, bubbleH;
        long sayUntil;

        void MakeBubble()
        {
            bubble = new View
            {
                Size2D = new Size2D(10, 10),
                ParentOrigin = ParentOrigin.TopLeft,
                PivotPoint = PivotPoint.TopLeft,
                PositionUsesPivotPoint = true,
                Opacity = 0f,
            };
            bubbleBg = Ui.Image("images/bubble.9.png", 10, 10);
            bubble.Add(bubbleBg);
            bubbleText = Labels.Label("", BubbleText / 2f, Fonts.Medium, Colors.Text);
            bubbleText.Ellipsis = false;
            // DALi's first baseline is the label's top + Roboto's ascent; Android's the card's padding + the font's top.
            bubbleText.Position2D = new Position2D((int)BubblePad, (int)(BubblePad + BubbleTop - Fonts.Ascent(BubbleText)));
            bubbleText.LineSpacing = BubbleLine - Fonts.LineHeight(BubbleText);
            bubble.Add(bubbleText);
            root.Add(bubble);
            bubbleSprite = new Sprite(bubble);
            bubbleSprite.Place(-2000f, -2000f, 1f, 1f, 0f, 0f);
        }

        /// <summary>Shows [text] in a bubble next to her for [ms]; she comes back if she was away.</summary>
        public void Say(string text, long ms)
        {
            if (!attached) return;
            text = text ?? "";
            Func<string, float> measure = s => Basics.Measure(s, BubbleText, 500);
            // Android: a layout as wide as the text (+1), at most 360 dp, three lines; the card hugs its widest line.
            float w = Math.Min(BubbleMaxW, (int)measure(text) + 1);
            var lines = PageMetrics.Wrap(text, measure, w, BubbleLines);
            float widest = 0f;
            foreach (var l in lines) widest = Math.Max(widest, measure(l));
            float h = BubbleTop + BubbleBottom + (lines.Count - 1) * BubbleLine;
            bubbleText.MultiLine = lines.Count > 1;
            bubbleText.Text = string.Join("\n", lines);
            // A little wider than the lines: the TV's layout must not wrap them again.
            bubbleText.Size2D = new Size2D((int)Math.Ceiling(widest) + 8, (int)Math.Ceiling(h));
            bubbleW = (int)(widest + 2 * BubblePad) + 1;
            bubbleH = (int)(h + 2 * BubblePad);
            bubbleBg.Size2D = new Size2D((int)bubbleW, (int)bubbleH);
            sayUntil = Now + ms;
            Wake();
        }

        void UpdateBubble(float dt, long now)
        {
            float want = now < sayUntil ? 1f : 0f;
            bubbleA += (want - bubbleA) * Math.Min(1f, dt * 7f);
            if (bubbleA < 0.01f && want == 0f) { bubbleA = 0f; bubbleSprite.Place(-2000f, -2000f, 1f, 1f, 0f, 0f); return; }
            float bx = x + 26f * D * scale, by = y - 34f * D * scale - bubbleH;
            if (bx + bubbleW > Ui.W - 24f * D) bx = x - 26f * D * scale - bubbleW;
            if (by < 16f * D) by = y + 30f * D * scale;
            bx = Ui.Clamp(bx, 16f * D, Ui.W - bubbleW - 16f * D);
            by = Ui.Clamp(by, 16f * D, Ui.H - bubbleH - 16f * D);
            bubbleSprite.Place(bx, by, 1f, 1f, 0f, bubbleA);
        }

        // ---- the frame -----------------------------------------------------------------------------------------------

        /// <summary>One frame towards the anchor (x, y, scale); dt in seconds. Only while <see cref="Attached"/>.</summary>
        public void Step(float dt, float ax, float ay, float aScale)
        {
            long now = Now;
            if (now < sayUntil) lastInput = now; // stay while talking
            StepFairy(dt, now - lastInput, ax, ay, aScale);
            UpdateBubble(dt, now);
        }

        bool OffScreen()
        {
            float m = 70f * D * scale;
            return x - m > Ui.W || x + m < 0 || y + m < 0 || y - m > Ui.H;
        }

        void StepFairy(float dt, long idleMs, float ax, float ay, float aScale)
        {
            time += dt;
            moving = false;
            bool away = idleMs > AwayMs;
            if (!away && (Gone || exiting))
            {
                // A key brought her back: she flies in from the side, normal size, in front of the UI.
                if (Gone) { x = Ui.W + 90f * D; y = ay; vx = vy = 0f; scale = aScale; vis = 1f; OnEvent?.Invoke("fairy_in"); }
                Gone = false; exiting = false; quickExit = false;
                lastAx = float.NaN;
            }
            if (Gone) { UpdateParticles(dt); return; }
            if (away && quickExit) { Vanish(flash: false); UpdateParticles(dt); return; }

            // Away: after AwayMs without input she shrinks where she is, rising a little, and flashes.
            if (away)
            {
                trickKind = -1;
                hopX = hopY = 0f;
                if (!exiting) { exiting = true; exitT = 0f; exitAtX = x; exitAtY = y; flying = false; }
                exitT += dt;
                ax = exitAtX;
                ay = exitAtY - 24f * D * exitT;
                aScale = ExitScale + (1f - ExitScale) * Math.Max(0f, 1f - exitT / 0.5f);
                if (exitT > 0.5f) { Vanish(flash: true); UpdateParticles(dt); return; }
            }
            energy += (1f - energy) * Math.Min(1f, dt * 5f);

            if (float.IsNaN(lastAx) || Math.Abs(ax - lastAx) + Math.Abs(ay - lastAy) > 24f * D)
            {
                flightDist = Hypot(ax - x, ay - y);
                flying = !exiting && flightDist > 30f * D;
            }
            lastAx = ax;
            lastAy = ay;

            // Wander (never visibly repeats) plus an occasional curious hop.
            float live = Liveliness;
            float wantWander = exiting ? 0f : energy * live * (flying ? 0.2f : 1f);
            wanderGain += (wantWander - wanderGain) * Math.Min(1f, dt * 2.5f);
            float s = scale;
            float wx = (Sin(time * 0.73f) * 0.6f + Sin(time * 1.37f + 1.3f) * 0.3f + Sin(time * 2.11f + 0.4f) * 0.1f) * 24f * D * s * wanderGain;
            float wy = (Sin(time * 0.91f + 2.0f) * 0.6f + Sin(time * 1.73f) * 0.3f + Sin(time * 2.93f + 1.1f) * 0.1f) * 13f * D * s * wanderGain
                       + Sin(time * 5.1f) * 2.5f * D * s * energy;
            hopTimer -= dt;
            if (hopTimer <= 0f)
            {
                hopTimer = 4f + Rnd() * 6f;
                if (!flying && energy > 0.5f && live > 0.4f)
                {
                    hopX = (Rnd() - 0.5f) * 110f * D * s;
                    hopY = (Rnd() - 0.65f) * 60f * D * s;
                }
            }
            float hopDecay = (float)Math.Exp(-dt * 1.4f);
            hopX *= hopDecay;
            hopY *= hopDecay;

            // Arc on long flights.
            float arc = 0f;
            if (flying && !exiting)
            {
                float dist = Hypot(ax - x, ay - y);
                float p = Ui.Clamp(1f - dist / flightDist, 0f, 1f);
                arc = -Sin((float)Math.PI * p) * Math.Min(110f * D, flightDist * 0.28f);
                if (p > 0.97f || dist < 6f * D) flying = false;
            }
            // Bored: a trick every 5-9 s (offsets on top of the hover point).
            bool bored = !away && idleMs > BoredMs && !flying && dashTimer <= 0f;
            if (bored || trickKind >= 0) StepTrick(dt, bored, s); else { trickPause = 2f; trickOX = trickOY = 0f; trickS = 1f; }
            float tx = ax + wx + hopX + trickOX, ty = ay + wy + hopY + arc + trickOY;
            if (dashTimer > 0f)
            {
                dashTimer -= dt;
                tx = dashX;
                ty = dashY;
            }

            // SmoothDamp (critically damped spring), frame-rate independent.
            float st = dashTimer > 0f ? 0.10f : trickKind >= 0 ? 0.11f : exiting ? 0.13f : flying ? 0.24f : 0.42f;
            float omega = 2f / st, k = omega * dt;
            float e = 1f / (1f + k + 0.48f * k * k + 0.235f * k * k * k);
            float cx = x - tx, tmp = (vx + omega * cx) * dt;
            vx = (vx - omega * tmp) * e;
            x = tx + (cx + tmp) * e;
            cx = y - ty;
            tmp = (vy + omega * cx) * dt;
            vy = (vy - omega * tmp) * e;
            y = ty + (cx + tmp) * e;

            scale += (aScale * trickS - scale) * Math.Min(1f, dt * (exiting ? 12f : 5f));
            Behind(exiting);
            float speed = FinishFrame(dt);
            // Hovering (wander, hops) stays below this speed and keeps up with its target: half the frame rate suffices.
            moving = speed > 120f * D || flying && Hypot(tx - x, ty - y) > 6f * D;
        }

        /// <summary>Advances the current trick (or waits for the next one); sets trickOX/trickOY/trickS.</summary>
        void StepTrick(float dt, bool bored, float s)
        {
            if (trickKind < 0)
            {
                trickOX = trickOY = 0f;
                trickS = 1f;
                if (!bored) return;
                trickPause -= dt;
                if (trickPause > 0f) return;
                trickKind = trickNext;
                trickNext = (trickNext + 1) % TrickDur.Length;
                trickT = 0f;
                trickDur = TrickDur[trickKind];
            }
            trickT += dt;
            float p = Ui.Clamp(trickT / trickDur, 0f, 1f), e = p * p * (3f - 2f * p), pi = (float)Math.PI, r = D * s;
            switch (trickKind)
            {
                case 0: { float a = e * 2f * pi; trickOX = Sin(a) * 46f * r; trickOY = -(1f - Cos(a)) * 46f * r; break; } // loop-the-loop
                case 1: { float a = e * 2f * pi; trickOX = Sin(a) * 82f * r; trickOY = Sin(2f * a) * 26f * r; break; }    // figure eight
                case 2: { float up = Sin(pi * e), a = e * 6f * pi; trickOX = Sin(a) * 24f * r * up; trickOY = -up * 92f * r; break; } // spiral
                case 3: // pirouette: two tight, fast circles with a ring of sparkles
                {
                    if (trickT - dt <= 0f) Burst(x, y, 14, 0.6f);
                    float a = e * 4f * pi, rr = Sin(pi * e) * 20f * r;
                    trickOX = Sin(a) * rr;
                    trickOY = -(1f - Cos(a)) * rr * 0.6f;
                    break;
                }
                default: { float kk = Sin(pi * e); trickS = 1f - 0.55f * kk; trickOX = Sin(e * 2f * pi) * 34f * r; trickOY = -kk * 54f * r; break; } // into the distance
            }
            if (p >= 1f)
            {
                trickKind = -1;
                trickOX = trickOY = 0f;
                trickS = 1f;
                trickPause = 5f + Rnd() * 4f;
            }
        }

        /// <summary>
        /// Gone: a short bright twinkle and a streak like a shooting star where she vanished ([flash]); then nothing is
        /// drawn until the next key. With [flash] false (the TV switched to another input) she simply disappears.
        /// </summary>
        void Vanish(bool flash)
        {
            Gone = true;
            exiting = false;
            quickExit = false;
            if (flash)
            {
                OnEvent?.Invoke("fairy_out");
                SpawnStar(x, y, 2.6f, 0.5f);
                const float dx = -0.86f, dy = 0.5f;
                for (int i = 0; i < 9; i++)
                {
                    float sp = (420f + Rnd() * 360f) * D, off = Rnd() * 10f * D;
                    Spawn(x + dx * off, y + dy * off, dx * sp, dy * sp, 0.35f + Rnd() * 0.45f, 0.22f + Rnd() * 0.3f);
                }
            }
            vis = 0f;
            ApplyPose(0f);
        }

        /// <summary>A sparkle that is guaranteed to use the four-pointed star sprite (every fourth pool slot).</summary>
        void SpawnStar(float px, float py, float size, float life)
        {
            for (int k = 0; k < N / 4; k++)
            {
                int i = (k * 4 + pNext / 4 * 4) % N;
                if (pAlive[i]) continue;
                pAlive[i] = true;
                aliveCount++;
                pX[i] = px; pY[i] = py; pVX[i] = 0f; pVY[i] = 0f;
                pLife[i] = 0f; pMax[i] = life; pSize[i] = size;
                pTw[i] = 1.57f; pTwF[i] = 0f;
                return;
            }
        }

        /// <summary>
        /// Leaving into the light: Android draws her behind the UI then (z below the pages) and a little fainter. Here the
        /// background shares the pages' layer, so she stays above them; only the fainter part is taken.
        /// </summary>
        void Behind(bool b)
        {
            if (b == isBehind) return;
            isBehind = b;
            root.Opacity = b ? 0.8f : 1f;
        }

        /// <summary>Tilt, wing beat, pose and sparkles: shared by the hover/flight path and the far-away pass. Returns her speed.</summary>
        float FinishFrame(float dt)
        {
            float live = Liveliness;
            float speed = (float)Math.Sqrt(vx * vx + vy * vy);
            tilt += (Ui.Clamp(vx / D * 0.012f, -24f, 24f) - tilt) * Math.Min(1f, dt * 8f);
            // A calm beat: ~2.2 Hz hovering (11 frames per beat at 25 fps), up to ~4 Hz in flight at 50 fps (12 frames).
            float flapHz = (2.2f + Math.Min(speed / (500f * D), 1f) * 1.8f) * (0.4f + 0.6f * energy);
            wingPhase += dt * 2f * (float)Math.PI * flapHz;
            if (wingPhase > 1000f) wingPhase -= (float)(2 * Math.PI * 150);

            ApplyPose(speed);

            // Sparkles: emission follows speed.
            float rate = OffScreen() ? 0f : (6f + Math.Min(speed / (9f * D), 46f)) * energy * (0.4f + 0.6f * live);
            emitAcc += rate * dt;
            while (emitAcc >= 1f)
            {
                emitAcc -= 1f;
                float a = Rnd() * 2f * (float)Math.PI, rr = Rnd() * 6f * D * scale;
                Spawn(x + Cos(a) * rr, y + Sin(a) * rr,
                      -vx * 0.10f + ((Rnd() - 0.5f) * 22f - 10f) * D * scale, -vy * 0.10f + ((Rnd() - 0.5f) * 16f + 10f) * D * scale,
                      // A long-lived trail while hovering; short in flight (every live sparkle is drawn each frame).
                      (0.4f + Rnd() * 0.6f) * scale, speed > 260f * D ? 0.4f + Rnd() * 0.35f : 1.2f + Rnd() * 1.0f);
            }
            UpdateParticles(dt);
            return speed;
        }

        void ApplyPose(float speed)
        {
            float s = scale, en = energy, rest = 1f - en;
            float pulse = Sin(time * 3.1f) * en;
            float boost = Math.Min(speed / (1500f * D), 0.25f);
            float hs = s * (1f + 0.05f * pulse + boost);
            halo.Place(x, y, hs, hs, 0f, (0.86f + 0.10f * pulse) * (0.6f + 0.4f * en) * vis);
            // Smooth beat: only sines (no |cos| kinks); the ghost wings trail by 0.75 rad.
            WingPose(0, wingPhase, 1f, s, en, rest);
            WingPose(4, wingPhase - 0.75f, 0.5f, s, en, rest);
            float cs = s * (1f + 0.03f * Sin(time * 5.3f) * en);
            core.Place(x, y, cs, cs, 0f, vis);
        }

        /// <summary>Places one set of four wings for [phase]; [alpha] &lt; 1 for the motion-blur ghosts.</summary>
        void WingPose(int b, float phase, float alpha, float s, float e, float rest)
        {
            float f = Sin(phase) * e, fl = Sin(phase + 0.6f) * e;
            float width = (0.82f + 0.18f * Cos(phase)) * e + 0.9f * rest; // foreshortening: the wing turns in depth
            // Seen at three quarters like the mockup: the right wings open wider than the left ones.
            float upperL = 26f - 10f * rest, upperR = 50f - 24f * rest, lowerL = 100f + 18f * rest, lowerR = 146f + 4f * rest;
            float wa = (0.82f - 0.2f * rest) * alpha * vis;
            wings[b].Place(x, y, s * width, s, tilt - (upperL + 15f * f), wa);
            wings[b + 1].Place(x, y, s * width, s, tilt + (upperR + 15f * f), wa);
            wings[b + 2].Place(x, y, s * width, s, tilt - (lowerL - 9f * fl), wa * 0.85f);
            wings[b + 3].Place(x, y, s * width, s, tilt + (lowerR - 9f * fl), wa * 0.85f);
        }

        void Spawn(float px, float py, float vx0, float vy0, float size, float life)
        {
            int i = pNext, tries = 0;
            while (pAlive[i] && tries < N) { i = (i + 1) % N; tries++; }
            if (pAlive[i]) return;
            pNext = (i + 1) % N;
            pAlive[i] = true;
            aliveCount++;
            pX[i] = px; pY[i] = py; pVX[i] = vx0; pVY[i] = vy0;
            pLife[i] = 0f; pMax[i] = life; pSize[i] = size;
            pTw[i] = Rnd() * 6.283f; pTwF[i] = 8f + Rnd() * 10f;
        }

        void UpdateParticles(float dt)
        {
            float g = 12f * D, damp = 1f - 0.9f * dt;
            for (int i = 0; i < N; i++)
            {
                if (!pAlive[i]) continue;
                float life = pLife[i] + dt;
                if (life >= pMax[i])
                {
                    pAlive[i] = false;
                    aliveCount--;
                    Park(sparks[i]);
                    continue;
                }
                pLife[i] = life;
                pVY[i] += g * dt;
                pVX[i] *= damp;
                pVY[i] *= damp;
                pX[i] += pVX[i] * dt;
                pY[i] += pVY[i] * dt;
                float kk = life / pMax[i], fade = 1f - kk;
                float a = fade * (float)Math.Sqrt(fade) * (0.6f + 0.4f * Sin(pTw[i] + life * pTwF[i]));
                float sc = pSize[i] * (1f - 0.45f * kk);
                sparks[i].Place(pX[i], pY[i], sc, sc, 0f, Ui.Clamp(a, 0f, 1f));
            }
        }

        /// <summary>xorshift32 in [0, 1).</summary>
        float Rnd()
        {
            uint v = rng;
            v ^= v << 13;
            v ^= v >> 17;
            v ^= v << 5;
            rng = v;
            return (v >> 8) * (1f / 16777216f);
        }

        static float Sin(float v) => (float)Math.Sin(v);
        static float Cos(float v) => (float)Math.Cos(v);
        static float Hypot(float a, float b) => (float)Math.Sqrt(a * a + b * b);
    }

    /// <summary>
    /// One fairy part. A frame writes only the values that changed, through SetProperty with PropertyValues that are
    /// disposed at once: no Position/Vector3/Rotation wrappers per frame (each is a native handle with a finalizer;
    /// ~330 of them per frame made the GC and the finalizer thread work hard). Invisible parts are not touched.
    /// </summary>
    sealed class Sprite
    {
        public readonly View View;
        float x = float.NaN, y = float.NaN, sx = float.NaN, sy = float.NaN, deg = float.NaN, a = float.NaN;
        static int iX = -1, iY, iSX, iSY, iA, iRot;
        static readonly Vector3 Z = new Vector3(0, 0, 1);
        public static bool Fast => iX >= 0 && iY >= 0 && iSX >= 0 && iSY >= 0 && iA >= 0 && iRot >= 0;

        public Sprite(View v)
        {
            View = v;
            if (iX == -1)
            {
                iX = v.GetPropertyIndex("positionX"); iY = v.GetPropertyIndex("positionY");
                iSX = v.GetPropertyIndex("scaleX"); iSY = v.GetPropertyIndex("scaleY");
                iA = v.GetPropertyIndex("opacity"); iRot = v.GetPropertyIndex("orientation");
                Diag.Note($"sprite properties: x={iX} y={iY} sx={iSX} sy={iSY} a={iA} rot={iRot}");
            }
        }

        public void Place(float nx, float ny, float nsx, float nsy, float ndeg, float na)
        {
            if (na <= 0.002f && a <= 0.002f) return; // stays invisible
            if (!Fast)
            {
                View.Position = new Position(nx, ny, 0); View.Scale = new Vector3(nsx, nsy, 1); View.Opacity = na;
                View.Orientation = new Rotation(new Radian(ndeg * (float)Math.PI / 180f), Z);
                return;
            }
            Set(iX, ref x, nx, 0.05f);
            Set(iY, ref y, ny, 0.05f);
            Set(iSX, ref sx, nsx, 0.001f);
            Set(iSY, ref sy, nsy, 0.001f);
            Set(iA, ref a, na, 0.002f);
            if (float.IsNaN(deg) || Math.Abs(ndeg - deg) > 0.05f)
            {
                deg = ndeg;
                using (var r = new Radian(ndeg * (float)Math.PI / 180f))
                using (var rot = new Rotation(r, Z))
                using (var pv = new PropertyValue(rot))
                    View.SetProperty(iRot, pv);
            }
        }

        void Set(int idx, ref float cur, float v, float eps)
        {
            if (!float.IsNaN(cur) && Math.Abs(cur - v) < eps) return;
            cur = v;
            using (var pv = new PropertyValue(v)) View.SetProperty(idx, pv);
        }
    }
}
