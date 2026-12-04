using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using static Navi.Core.Strings;

namespace Navi.Core.Api.Setup
{
    /// <summary>
    /// The phone page's stylesheet and script (Android's SetupAssets), served as its own files (<c>/setup/app.css</c>,
    /// <c>/setup/app.js</c>) so its CSP allows no inline code (<c>script-src 'self'; style-src 'self'</c>). The address
    /// carries the content's hash, so a phone caches them and still gets a new version at once. Navi's look: the subpages'
    /// dark gradient, calm glass cards, light pill buttons; a light variant follows the phone's setting. Touch targets
    /// ≥ 44 px, nothing wider than the screen. Android's files, with two fixes found in the phone shots (the „now“ card's eyebrow in
    /// its accent: `.now p` outranked `.eyebrow`; a numbered step's first field label on the number's line).
    /// </summary>
    internal static class SetupAssets
    {
        public const string CssPath = "/setup/app.css";
        public const string JsPath = "/setup/app.js";

        public static readonly string CssVersion = Hash(Css);
        public static readonly string JsVersion = Hash(Js);

        /// <summary>The answer for [path] when it is one of the page's files, else null.</summary>
        public static ApiResponse Serve(string path)
        {
            string type, body;
            if (path == CssPath) { type = "text/css; charset=utf-8"; body = Css; }
            else if (path == JsPath) { type = "text/javascript; charset=utf-8"; body = Js; }
            else return null;
            var r = new ApiResponse { Status = 200, ContentType = type, Body = Encoding.UTF8.GetBytes(body) };
            r.Headers["Cache-Control"] = "private, max-age=86400";
            return r;
        }

        /// <summary>
        /// The script's texts in the UI language and the weather pictures' file names (<see cref="Data.WeatherArt.Aliases"/>),
        /// as JSON that can never close the script element it stands in ('&lt;' escaped).
        /// </summary>
        public static string Texts() => Json.Write(new Dictionary<string, object>
        {
            ["copied"] = T("web.copied"), ["uploading"] = T("web.uploading"), ["saved"] = T("web.saved"), ["saving"] = T("web.saving"),
            ["error"] = T("common.error_detail", "{0}"), ["pasteHint"] = T("web.paste_hint"), ["offline"] = T("web.offline"),
            ["wxSaved"] = T("web.weather.saved", "{0}"), ["wxUnknown"] = T("web.weather.unknown", "{0}"),
            ["aliases"] = Data.WeatherArt.Aliases.ToDictionary(kv => kv.Key, kv => (object)kv.Value),
        }).Replace("<", "\\u003c");

        static string Hash(string s)
        {
            using (var sha = SHA256.Create())
                return string.Concat(sha.ComputeHash(Encoding.UTF8.GetBytes(s)).Take(6).Select(b => b.ToString("x2")));
        }

        public const string Css = @":root{color-scheme:dark;--bg1:#101d39;--bg2:#2c3d5c;--fg:#f3f6fc;--mut:#a9b5cc;--card:rgba(255,255,255,.06);--card2:rgba(255,255,255,.1);
--line:rgba(255,255,255,.13);--field:rgba(6,14,32,.55);--pri:#f2f4fa;--onpri:#101d39;--ok:#86dcaa;--okbg:rgba(47,174,102,.22);--warn:#f6c56b;
--warnbg:rgba(246,197,107,.16);--bad:#ff9d96;--badbg:rgba(255,120,110,.15);--focus:#a9c8ff}
@media (prefers-color-scheme:light){:root{color-scheme:light;--bg1:#eef2f8;--bg2:#d9e1ee;--fg:#16223d;--mut:#55617b;--card:rgba(255,255,255,.7);
--card2:#fff;--line:rgba(27,40,72,.15);--field:#fff;--pri:#1b2848;--onpri:#fff;--ok:#1d7a47;--okbg:rgba(47,174,102,.16);--warn:#8a5900;
--warnbg:rgba(246,197,107,.32);--bad:#b42318;--badbg:rgba(180,35,24,.1);--focus:#2d5fd1}}
[hidden]{display:none!important}*{box-sizing:border-box}html{background:var(--bg1);-webkit-text-size-adjust:100%;text-size-adjust:100%}
body{margin:0;min-height:100vh;background:linear-gradient(180deg,var(--bg1),var(--bg2)) no-repeat;color:var(--fg);
font:16px/1.5 system-ui,-apple-system,""Segoe UI"",Roboto,sans-serif;overflow-wrap:break-word;-webkit-tap-highlight-color:transparent}
main{max-width:600px;margin:0 auto;padding:20px 16px 64px}
:focus-visible{outline:3px solid var(--focus);outline-offset:2px}
h1{font-size:30px;line-height:1.15;margin:0 0 6px;letter-spacing:-.01em}h2,h3{line-height:1.25}
p{margin:10px 0}.lead{color:var(--mut);margin:0 0 22px}.muted{color:var(--mut)}
.tv{display:flex;align-items:center;gap:9px;color:var(--mut);font-size:15px;margin:2px 0 14px}
.tv::before{content:"""";flex:none;width:9px;height:9px;border-radius:50%;background:var(--ok)}
.now{border:1px solid rgba(246,197,107,.5);background:linear-gradient(180deg,rgba(246,197,107,.11),rgba(246,197,107,.03));border-radius:22px;padding:18px 18px 14px;margin:0 0 8px}
.now.done{border-color:rgba(134,220,170,.45);background:linear-gradient(180deg,rgba(47,174,102,.14),rgba(47,174,102,.03))}
.now h2{font-size:23px;margin:2px 0 2px}.now p{color:var(--mut);margin:4px 0 6px}
.now .eyebrow{font-size:13px;font-weight:700;letter-spacing:.04em;text-transform:uppercase;color:var(--warn);margin:0}.now.done .eyebrow{color:var(--ok)}
.group{font-size:13px;font-weight:700;letter-spacing:.08em;text-transform:uppercase;color:var(--mut);margin:30px 6px 10px}
details.sec{background:var(--card);border:1px solid var(--line);border-radius:18px;margin:0 0 10px}
details.sec[open]{background:var(--card2)}
summary{display:flex;align-items:center;gap:12px;min-height:64px;padding:13px 16px;cursor:pointer;list-style:none;border-radius:18px}
summary::-webkit-details-marker{display:none}
.s-main{flex:1;min-width:0}.s-title{display:block;font-size:18px;font-weight:650;line-height:1.3}
.s-line{display:flex;flex-wrap:wrap;align-items:center;gap:4px 8px;margin-top:4px}
.s-sub{flex:1 1 140px;min-width:0;font-size:14px;line-height:1.35;color:var(--mut);display:-webkit-box;-webkit-line-clamp:2;-webkit-box-orient:vertical;overflow:hidden}
.s-go{flex:none;display:flex;align-items:center;gap:8px;font-size:15px;font-weight:600;color:var(--mut)}
.s-go::after{content:"""";width:8px;height:8px;margin:0 3px 3px 0;border-right:2px solid currentColor;border-bottom:2px solid currentColor;transform:rotate(45deg)}
details[open]>summary .s-go{font-size:0;gap:0}details[open]>summary .s-go::after{transform:rotate(-135deg);margin:4px 3px 0 0}
.chip{display:inline-block;max-width:100%;font-size:13px;font-weight:650;line-height:1.35;padding:3px 10px;border-radius:99px;background:var(--card2);
color:var(--mut);white-space:nowrap;overflow:hidden;text-overflow:ellipsis;vertical-align:middle}
.chip.ok{background:var(--okbg);color:var(--ok)}.chip.warn{background:var(--warnbg);color:var(--warn)}
.body{padding:0 16px 16px}.body>p:first-child{margin-top:0}
.step{display:flex;gap:12px;margin:16px 0 8px}.step .st{flex:1;min-width:0}.step .st>:first-child,.step .st>form>.lab:first-of-type{margin-top:3px}
.n{flex:none;width:30px;height:30px;border-radius:50%;display:flex;align-items:center;justify-content:center;font-weight:700;font-size:15px;background:var(--warnbg);color:var(--warn)}
.done{display:flex;align-items:center;gap:12px;font-weight:600;margin:6px 0 12px}
.done::before{content:""✓"";flex:none;width:30px;height:30px;border-radius:50%;display:flex;align-items:center;justify-content:center;background:var(--okbg);color:var(--ok)}
.btn{display:flex;align-items:center;justify-content:center;gap:8px;width:100%;min-height:50px;padding:12px 20px;margin:14px 0 4px;border-radius:99px;
border:1.5px solid var(--line);background:transparent;color:var(--fg);font:inherit;font-weight:650;line-height:1.3;text-align:center;text-decoration:none;cursor:pointer}
.btn.pri{background:var(--pri);border-color:var(--pri);color:var(--onpri)}.btn.bad{color:var(--bad);border-color:var(--bad);background:transparent}
.btn.ext::after{content:""↗"";font-weight:400}.btn.go::after{content:""→""}.btn:disabled{opacity:.6;cursor:progress}
.step .btn{margin-top:4px}
.file{position:relative;overflow:hidden}.file input{position:absolute;inset:0;width:100%;height:100%;opacity:0;cursor:pointer;font-size:0}
.mini{flex:none;min-width:44px;min-height:44px;padding:8px 14px;border:0;border-radius:12px;background:var(--card2);color:var(--fg);font:inherit;font-size:15px;font-weight:600;cursor:pointer}
.lab{display:block;font-weight:600;font-size:15px;margin:16px 2px 6px;padding:0}
input,select,textarea{font:inherit;font-size:16px;color:var(--fg)}
input[type=text],input[type=password],input[type=search],input:not([type]),select,textarea{display:block;width:100%;min-height:50px;padding:12px 14px;
border-radius:14px;border:1.5px solid var(--line);background:var(--field)}
textarea{resize:vertical}select{appearance:auto}
.field{display:flex;align-items:center;gap:6px;padding:3px;border-radius:14px;border:1.5px solid var(--line);background:var(--field)}
.field:focus-within{border-color:var(--focus)}.field input{flex:1;min-width:0;min-height:44px;border:0;background:transparent;padding:8px 11px;outline:none}
.hint{display:block;font-size:14px;color:var(--mut);margin:6px 2px 0}.hint.ok{color:var(--ok)}.hint.bad{color:var(--bad)}
.copy{display:flex;align-items:center;gap:8px;padding:3px 3px 3px 14px;border-radius:14px;border:1.5px solid var(--line);background:var(--field)}
.copy code{flex:1;min-width:0;font:14px/1.4 ui-monospace,Menlo,Consolas,monospace;word-break:break-all}
fieldset{border:0;margin:0;padding:0;min-width:0}legend{display:block;width:100%}
.check{display:flex;align-items:center;gap:12px;min-height:48px;padding:4px 2px;cursor:pointer}
.check input{flex:none;width:24px;height:24px;margin:0;accent-color:var(--ok)}.check span{min-width:0}.check .id{font-size:13px;word-break:break-all}
.rows .row{display:flex;align-items:center;gap:6px;border-top:1px solid var(--line)}.rows .row:first-child{border-top:0}.rows .check{flex:1;min-width:0}
.sub{border-top:1px solid var(--line);margin-top:18px;padding-top:4px}
.sub h3{display:flex;flex-wrap:wrap;align-items:center;gap:6px 8px;font-size:17px;margin:12px 0 0}
.msg{padding:12px 14px;border-radius:14px;background:var(--badbg);margin:4px 0 12px}.msg.ok{background:var(--okbg)}
[data-flash]:focus{outline:none}.success~form .btn.pri,.success~.step .btn.pri{background:transparent;border-color:var(--line);color:var(--fg)}
.success,.result{text-align:center;padding:8px 0 6px}.success h3{font-size:21px;margin:0 0 4px}
.tick{width:68px;height:68px;margin:6px auto 12px;border-radius:50%;background:#86dcaa;color:#0e2a1a;display:flex;align-items:center;justify-content:center;font-size:36px;font-weight:700}
.pin input{font-size:28px;letter-spacing:.3em;text-align:center}
@media (max-width:360px){main{padding:16px 12px 56px}h1{font-size:26px}summary{padding:12px 13px;gap:8px}.body{padding:0 13px 14px}.s-go{font-size:14px}}
";

        public const string Js = @"(function () {
'use strict';
var T = {};
try { T = JSON.parse(document.getElementById('navi-texts').textContent); } catch (e) {}
var main = document.querySelector('main');
if (!main) return;
function byId(id) { return document.getElementById(id); }
function sec(id) { var d = id && byId(id); return d && d.tagName === 'DETAILS' ? d : null; }
function fill(s, v) { return String(s || '').replace('{0}', v); }

/* Opens section id and brings it (or its message) into view. */
function show(id, smooth) {
  var d = sec(id); if (!d) return false;
  d.open = true;
  var m = d.querySelector('[data-flash]');
  requestAnimationFrame(function () {
    (m || d).scrollIntoView({ block: m ? 'center' : 'start', behavior: smooth ? 'smooth' : 'auto' });
    if (m) m.focus({ preventScroll: true });
  });
  return true;
}

/* The server's page in place: the top card and every summary; the whole section for ""at"", and a section whose
   status changed unless the person is typing in it. Other sections keep what was typed. */
function swap(html, at) {
  var doc = new DOMParser().parseFromString(html, 'text/html');
  var nm = doc.querySelector('main');
  if (!nm) { location.reload(); return; }
  var fresh = nm.querySelectorAll('details.sec'), cur = main.querySelectorAll('details.sec'), i;
  var same = fresh.length > 0 && fresh.length === cur.length;
  for (i = 0; same && i < fresh.length; i++) if (cur[i].id !== fresh[i].id) same = false;
  if (!same) {
    var open = [];
    for (i = 0; i < cur.length; i++) if (cur[i].open) open.push(cur[i].id);
    main.innerHTML = nm.innerHTML;
    open.forEach(function (id) { var d = sec(id); if (d) d.open = true; });
  } else {
    var now = nm.querySelector('#now'), oldNow = byId('now');
    if (now && oldNow) oldNow.replaceWith(document.importNode(now, true));
    for (i = 0; i < fresh.length; i++) {
      var f = fresh[i], c = cur[i], fs = f.querySelector('summary'), cs = c.querySelector('summary');
      var changed = fs && cs && fs.innerHTML !== cs.innerHTML;
      if (f.id === at || (changed && !c.contains(document.activeElement))) {
        var n = document.importNode(f, true); n.open = c.open || f.id === at; c.replaceWith(n);
      } else if (changed) cs.replaceWith(document.importNode(fs, true));
    }
  }
  main.setAttribute('data-sig', nm.getAttribute('data-sig') || '');
  if (at) show(at, true);
}

function load(url, at, then) {
  fetch(url, { credentials: 'same-origin' }).then(function (r) { return r.text(); })
    .then(function (h) { swap(h, at); if (then) then(); }, function () {});
}

/* A form saves in place: the server answers 303 back to its section, fetch follows, the section is swapped in. */
document.addEventListener('submit', function (e) {
  var f = e.target;
  if (!f.hasAttribute || !f.hasAttribute('data-ajax') || !window.fetch || !window.DOMParser) return;
  e.preventDefault();
  var b = e.submitter || f.querySelector('button:not([type=button])'), label = b ? b.textContent : '';
  if (b) { b.disabled = true; b.textContent = T.saving || label; }
  fetch(f.action, { method: 'POST', body: new URLSearchParams(new FormData(f)), credentials: 'same-origin' })
    .then(function (r) { return r.text(); })
    .then(function (h) { swap(h, f.getAttribute('data-at') || ''); }, function () {
      if (b) { b.disabled = false; b.textContent = label; }
      var p = document.createElement('p'); p.className = 'msg'; p.setAttribute('role', 'alert'); p.textContent = T.offline;
      f.parentNode.insertBefore(p, f);
    });
});

document.addEventListener('click', function (e) {
  var t = e.target.closest ? e.target.closest('[data-copy],[data-paste],[data-move],a[data-open]') : null;
  if (!t) return;
  if (t.hasAttribute('data-open')) {
    var id = t.getAttribute('data-open');
    if (sec(id)) { e.preventDefault(); history.replaceState(null, '', '#' + id); show(id, true); }
  } else if (t.hasAttribute('data-copy')) copy(t);
  else if (t.hasAttribute('data-paste')) paste(t.getAttribute('data-paste'));
  else move(t, Number(t.getAttribute('data-move')));
});

function copy(b) {
  var c = byId(b.getAttribute('data-copy')); if (!c) return;
  var done = function () { b.textContent = T.copied; };
  if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(c.textContent).then(done, function () { select(c); });
  else select(c);
}
function select(el) { var r = document.createRange(); r.selectNodeContents(el); var s = window.getSelection(); s.removeAllRanges(); s.addRange(r); }

/* The clipboard where the browser lets the page read it, else the field focused with a hint to paste by hand. */
function paste(id) {
  var f = byId(id), h = byId(id + '-p'); if (!f) return;
  var hand = function () { f.focus(); if (f.select) f.select(); if (h) { h.textContent = T.pasteHint; h.hidden = false; } };
  if (navigator.clipboard && navigator.clipboard.readText) navigator.clipboard.readText().then(function (t) {
    t = (t || '').trim(); if (t) { f.value = t; if (h) h.hidden = true; } else hand();
  }, hand);
  else hand();
}

/* Zuhause's favourites: up and down; the boxes are sent in the page's order. */
function move(b, d) {
  var r = b.parentNode, p = r.parentNode, s = d < 0 ? r.previousElementSibling : r.nextElementSibling;
  if (s) p.insertBefore(d < 0 ? r : s, d < 0 ? s : r);
  b.focus();
}

document.addEventListener('change', function (e) {
  var t = e.target, u = t.getAttribute && t.getAttribute('data-upload');
  if (u === 'music') upMusic(t);
  else if (u === 'weather') upWeather(t);
  else if (t.name === 'open' && t.checked && t.form && t.form.elements.password) t.form.elements.password.value = '';
});
document.addEventListener('input', function (e) {
  var t = e.target;
  if (t.name === 'password' && t.value && t.form && t.form.elements.open) t.form.elements.open.checked = false;
});

function status(i) { var d = i.closest('details'); return d && d.querySelector('[data-status]'); }
function after(at, msg, ok) {
  load('/setup?at=' + encodeURIComponent(at), at, function () {
    var d = sec(at), s = d && d.querySelector('[data-status]');
    if (s && msg) { s.textContent = msg; s.className = 'hint ' + (ok ? 'ok' : 'bad'); }
  });
}

function upMusic(i) {
  var f = i.files[0], s = status(i); if (!f) return;
  if (s) s.textContent = T.uploading;
  fetch('/setup/music', { method: 'PUT', body: f, credentials: 'same-origin',
    headers: { 'Content-Type': f.type || 'application/octet-stream', 'X-Name': encodeURIComponent(f.name) } })
    .then(function (r) { return r.json(); })
    .then(function (j) { if (j.ok) after('music', T.saved, true); else if (s) s.textContent = fill(T.error, j.error); },
      function () { if (s) s.textContent = T.offline; });
}

/* Start's weather pictures: each file by its name, scaled to 960 x 540 (cover) here, sent as a JPEG. */
function upWeather(i) {
  var fs = [].slice.call(i.files), n = 0, bad = [], err = [], s = status(i);
  if (!fs.length) return;
  if (s) s.textContent = T.uploading;
  function next() {
    var f = fs.shift(); if (!f) return done();
    var id = (T.aliases || {})[f.name.replace(/\.[^.]*$/, '').trim().toLowerCase()];
    if (!id) { bad.push(f.name); return next(); }
    var u = URL.createObjectURL(f), img = new Image(), fail = function () { err.push(f.name); next(); };
    img.onerror = function () { URL.revokeObjectURL(u); fail(); };
    img.onload = function () {
      var c = document.createElement('canvas'), k = Math.max(960 / img.width, 540 / img.height), w = img.width * k, h = img.height * k;
      c.width = 960; c.height = 540;
      c.getContext('2d').drawImage(img, (960 - w) / 2, (540 - h) / 2, w, h);
      URL.revokeObjectURL(u);
      c.toBlob(function (b) {
        if (!b) return fail();
        fetch('/setup/weather/' + id, { method: 'PUT', body: b, credentials: 'same-origin', headers: { 'Content-Type': 'image/jpeg' } })
          .then(function (r) { return r.json(); }).then(function (j) { if (j.ok) n++; else err.push(f.name); next(); }, fail);
      }, 'image/jpeg', 0.85);
    };
    img.src = u;
  }
  function done() {
    var m = [fill(T.wxSaved, n)];
    if (bad.length) m.push(fill(T.wxUnknown, bad.join(', ')));
    if (err.length) m.push(fill(T.error, err.join(', ')));
    after('weather', m.join(' · '), !bad.length && !err.length);
  }
  next();
}

/* Something changed elsewhere (the TV went on to the next step, a service connected on the TV): refresh. */
var timer = setInterval(function () {
  if (document.hidden || !main.getAttribute('data-sig')) return;
  fetch('/setup/now', { credentials: 'same-origin' }).then(function (r) {
    if (!r.ok) { clearInterval(timer); return null; }
    return r.json();
  }).then(function (j) {
    if (j && j.sig && j.sig !== main.getAttribute('data-sig')) load('/setup', null);
  }, function () {});
}, 4000);

if (location.hash) show(location.hash.slice(1), false);
window.addEventListener('hashchange', function () { show(location.hash.slice(1), true); });
})();
";
    }
}
