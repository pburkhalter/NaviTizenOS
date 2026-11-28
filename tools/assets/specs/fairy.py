"""The fairy: a 1:1 port of the Android app's FairySprites (radial gradients, bezier wings, rims) to an HTML canvas, her
speech bubble (Android's Bubble), the app icon (the fairy in her rest pose, src/Navi/shared/res/navi.png) and the toast
that stands in for her while she is switched off (Android 12's toast: its frame and the app icon at its size)."""
from specs import D

UR = 32  # the speech bubble's corner (Android: 16 dp, dark fill, light 1.2 dp rim)
TR, TR2 = 44, 56  # the toast's corners: 28 dp, at most half its height (a pill at one line of 88 px, two lines 128 px)
KIND = "canvas"
# The wings' roots, where Fairy.Wing pivots them: upper (6 + 15, 6 + 96) dp = (42, 204) px, lower (6 + 8, 6 + 46) dp =
# (28, 104) px.


def items(android):
    # The halo: 190 dp across, cut to 0.9 of its radius like Android's (the tail adds less than 1/255; a smaller quad).
    return [("halo", 342, 342), ("core", 168, 168), ("wing_upper", 84, 216), ("wing_lower", 56, 116),
            ("wing_upper_soft", 84, 216), ("wing_lower_soft", 56, 116), ("dot", 20, 20), ("star", 36, 36),
            ("bubble.9", 2 * UR + 40 + 2, 2 * UR + 40 + 2),
            ("navi_icon", 512, 512, None, "src/Navi/shared/res/navi.png"),
            ("toast.9", 2 * TR + 2 + 2, 2 * TR + 2 + 2), ("toast2.9", 2 * TR2 + 2 + 2, 2 * TR2 + 2 + 2), ("toast_icon", 38, 38)]


JS = r"""
const UR = %(UR)d, TR = %(TR)d, TR2 = %(TR2)d;
// A radial gradient of radius R (default: the image's half width), the image cut to its inner part (Android's extent).
function radial(name, cols, stops, R) { at(name, (w) => { const r = w / 2, gr = g.createRadialGradient(r, r, 0, r, r, R || r);
  cols.forEach((cl, i) => gr.addColorStop(stops[i], rgba(cl[0], cl[1]))); g.fillStyle = gr; g.beginPath(); g.arc(r, r, r, 0, 7); g.fill(); }); }
radial('core', [[1,0xFFFFFF],[1,0xFFFFFF],[.95,0xF2F8FF],[.70,0xD6E6FF],[.25,0xA8CCFF],[0,0]], [0,.34,.47,.56,.72,1]);
radial('halo', [[.55,0xDCEBFF],[.30,0xA8CCFF],[.12,0x76A8F0],[.04,0x5A8AE0],[0,0]], [0,.22,.42,.66,1], 190 * D / 2);
radial('dot', [[1,0xFFFFFF],[.70,0xD2E8FF],[0,0]], [0,.32,1]);
at('star', (w) => { const r = w / 2, gr = g.createRadialGradient(r, r, 0, r, r, r * .45);
  gr.addColorStop(0, '#fff'); gr.addColorStop(.35, rgba(.5, 0xCDE4FF)); gr.addColorStop(1, 'rgba(0,0,0,0)');
  g.fillStyle = gr; g.beginPath(); g.arc(r, r, r * .45, 0, 7); g.fill(); g.lineWidth = 2.2; g.lineCap = 'round';
  let l = g.createLinearGradient(0, r, w, r); l.addColorStop(0, 'rgba(255,255,255,0)'); l.addColorStop(.5, 'rgba(255,255,255,.9)'); l.addColorStop(1, 'rgba(255,255,255,0)');
  g.strokeStyle = l; g.beginPath(); g.moveTo(1, r); g.lineTo(w - 1, r); g.stroke();
  l = g.createLinearGradient(r, 0, r, w); l.addColorStop(0, 'rgba(255,255,255,0)'); l.addColorStop(.5, 'rgba(255,255,255,.9)'); l.addColorStop(1, 'rgba(255,255,255,0)');
  g.strokeStyle = l; g.beginPath(); g.moveTo(r, 1); g.lineTo(r, w - 1); g.stroke(); });
function wingPath(w, h) { const p = new Path2D(); p.moveTo(w*.5, h);
  p.bezierCurveTo(w*.04, h*.78, -w*.04, h*.26, w*.40, h*.02); p.bezierCurveTo(w*.62, -h*.02, w*1.04, h*.30, w*.93, h*.56);
  p.bezierCurveTo(w*.86, h*.76, w*.64, h*.90, w*.5, h); p.closePath(); return p; }
function wing(name, w, h, soft) { const m = 6 * D; at(name, () => { g.translate(m, m); const p = wingPath(w, h);
  if (soft) { g.filter = `blur(${3*D}px)`; g.fillStyle = rgba(.40, 0xDCE8FF); g.fill(p); g.filter = 'none'; return; }
  g.filter = `blur(${4*D}px)`; g.fillStyle = rgba(.25, 0xB4D6FF); g.fill(p); g.filter = 'none';
  const gr = g.createLinearGradient(w*.5, h, w*.5, 0); gr.addColorStop(0, rgba(.55, 0xF0F4FF)); gr.addColorStop(.45, rgba(.28, 0xDCE6FF)); gr.addColorStop(1, rgba(.20, 0xD2E0FF));
  g.fillStyle = gr; g.fill(p); g.lineWidth = 1.3 * D; g.strokeStyle = rgba(.70, 0xF4FAFF); g.stroke(p);
  const v = new Path2D(); v.moveTo(w*.5, h); v.quadraticCurveTo(w*.52, h*.45, w*.48, h*.10); v.moveTo(w*.5, h*.62);
  v.quadraticCurveTo(w*.70, h*.48, w*.84, h*.44); v.moveTo(w*.5, h*.48); v.quadraticCurveTo(w*.30, h*.36, w*.18, h*.30);
  g.lineWidth = .8 * D; g.lineCap = 'round'; g.strokeStyle = 'rgba(255,255,255,.19)'; g.stroke(v); }); }
wing('wing_upper', 30*D, 96*D, false); wing('wing_lower', 16*D, 46*D, false);
wing('wing_upper_soft', 30*D, 96*D, true); wing('wing_lower_soft', 16*D, 46*D, true);
// The fairy's speech bubble (Android's Bubble: 0xE0121630 fill, 0x66C8DCFF rim of 1.2 dp).
at('bubble.9', (W, H) => { const w = W - 2, h = H - 2, p = rr(1, 1, w, h, UR); g.fillStyle = 'rgba(18,22,48,.88)'; g.fill(p);
  g.lineWidth = 1.2 * D; g.strokeStyle = 'rgba(200,220,255,.40)'; g.stroke(rr(1 + .6 * D, 1 + .6 * D, w - 1.2 * D, h - 1.2 * D, UR - .6 * D));
  g.fillStyle = '#000'; g.fillRect(1 + UR, 0, w - 2 * UR, 1); g.fillRect(0, 1 + UR, 1, h - 2 * UR); });
// App icon: the fairy in her rest pose (wings rotate about their root in the centre of the ball); drawn for 512 px,
// smaller ones scale its wings, blur and lines (u).
function naviIcon(w) { const u = w / 512, cx = w / 2, cy = w * .54; g.fillStyle = '#0e1330'; g.fillRect(0, 0, w, w);
  const hr = w * .46, gr = g.createRadialGradient(cx, cy, 0, cx, cy, hr);
  [[.55,0xDCEBFF,0],[.30,0xA8CCFF,.22],[.12,0x76A8F0,.42],[.04,0x5A8AE0,.66],[0,0,1]].forEach(([a, c, st]) => gr.addColorStop(st, rgba(a, c)));
  g.fillStyle = gr; g.beginPath(); g.arc(cx, cy, hr, 0, 7); g.fill();
  const k = 2.3 * u; [[-100, 16, 46, .85], [146, 16, 46, .85], [-26, 30, 96, 1], [50, 30, 96, 1]].forEach(([deg, ww, hh, a]) => {
    const W = ww * k, H = hh * k, p = wingPath(W, H); g.save(); g.translate(cx, cy); g.rotate(deg * Math.PI / 180); g.translate(-W / 2, -H);
    g.globalAlpha = a; g.filter = `blur(${8 * u}px)`; g.fillStyle = rgba(.25, 0xB4D6FF); g.fill(p); g.filter = 'none';
    const lg = g.createLinearGradient(W/2, H, W/2, 0); lg.addColorStop(0, rgba(.55, 0xF0F4FF)); lg.addColorStop(.45, rgba(.28, 0xDCE6FF)); lg.addColorStop(1, rgba(.2, 0xD2E0FF));
    g.fillStyle = lg; g.fill(p); g.lineWidth = 3 * u; g.strokeStyle = rgba(.75, 0xF4FAFF); g.stroke(p); g.restore(); });
  const cr = w * .17, cg = g.createRadialGradient(cx, cy, 0, cx, cy, cr);
  [[1,0xFFFFFF,0],[1,0xFFFFFF,.34],[.95,0xF2F8FF,.47],[.70,0xD6E6FF,.56],[.25,0xA8CCFF,.72],[0,0,1]].forEach(([a, c, st]) => cg.addColorStop(st, rgba(a, c)));
  g.fillStyle = cg; g.beginPath(); g.arc(cx, cy, cr, 0, 7); g.fill(); }
at('navi_icon', naviIcon);
at('toast_icon', naviIcon);
// The toast (Android 12's toast frame: #191C1E, opaque): a 9-patch stretching its straight middle only (2 px each way;
// at one line the pill is exactly its two corners high).
function toast(name, r) { at(name, (W, H) => { const w = W - 2, h = H - 2; g.fillStyle = '#191c1e'; g.fill(rr(1, 1, w, h, r));
  g.fillStyle = '#000'; g.fillRect(1 + r, 0, w - 2 * r, 1); g.fillRect(0, 1 + r, 1, h - 2 * r); }); }
toast('toast.9', TR); toast('toast2.9', TR2);
""" % {"UR": UR, "TR": TR, "TR2": TR2}
