#!/usr/bin/env python3
"""Compiles the app's custom DALi shaders in WebGL 1 (GLSL ES 1.00, the dialect of DALi 1.4 on Tizen 5.0) in headless
Chrome, so a syntax or precision error shows on the Mac and not only on a TV (no TV is needed or contacted). Every
C# file under src/ with a `const string …VertexShader = @"…"` and `…FragmentShader = @"…"` pair is linked twice: as it
is, and with the fragment shader's GL_FRAGMENT_PRECISION_HIGH branch off (a GPU without highp in fragment shaders).

    python3 -I tools/glsl_check.py
"""
import glob, json, os, re, subprocess, sys, tempfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CHROME = "/Applications/Google Chrome.app/Contents/MacOS/Google Chrome"
PAIR = re.compile(r'const string (\w*)VertexShader = @"(.*?)";.*?const string \1FragmentShader = @"(.*?)";', re.S)


def programs():
    out = []
    for path in sorted(glob.glob(os.path.join(ROOT, "src/**/*.cs"), recursive=True)):
        text = open(path, encoding="utf-8").read()
        for prefix, vs, fs in PAIR.findall(text):
            name = os.path.relpath(path, ROOT) + (":" + prefix if prefix else "")
            vs, fs = vs.replace('""', '"'), fs.replace('""', '"')  # C# verbatim strings
            out.append((name, vs, fs))
            out.append((name + " (mediump)", vs, fs.replace("#ifdef GL_FRAGMENT_PRECISION_HIGH", "#if 0")))
    return out


def main():
    progs = programs()
    if not progs:
        sys.exit("no shaders found")
    page = """<!doctype html><pre id=o></pre><script>
const gl = document.createElement('canvas').getContext('webgl'), out = [];
for (const [name, vs, fs] of PROGS) {
  const p = gl.createProgram(); let ok = true;
  for (const [t, s] of [[gl.VERTEX_SHADER, vs], [gl.FRAGMENT_SHADER, fs]]) {
    const x = gl.createShader(t); gl.shaderSource(x, s); gl.compileShader(x);
    if (!gl.getShaderParameter(x, gl.COMPILE_STATUS)) { ok = false; out.push('FAIL ' + name + ': ' + gl.getShaderInfoLog(x)); }
    gl.attachShader(p, x);
  }
  gl.linkProgram(p);
  if (ok && !gl.getProgramParameter(p, gl.LINK_STATUS)) { ok = false; out.push('FAIL ' + name + ': ' + gl.getProgramInfoLog(p)); }
  if (ok) out.push('ok ' + name);
}
document.getElementById('o').textContent = out.join('\\n');
</script>""".replace("PROGS", json.dumps(progs))
    with tempfile.TemporaryDirectory() as tmp:
        html = os.path.join(tmp, "glsl.html")
        open(html, "w").write(page)
        dom = subprocess.run([CHROME, "--headless=new", "--use-angle=swiftshader", "--enable-unsafe-swiftshader", "--dump-dom",
                              f"--user-data-dir={os.path.join(tmp, 'profile')}", "file://" + html],
                             capture_output=True, text=True, check=True).stdout
    m = re.search(r'<pre id="o">(.*?)</pre>', dom, re.S)
    lines = (m.group(1) if m else "FAIL no result (WebGL unavailable?)").replace("&amp;", "&").replace("&lt;", "<").splitlines()
    for line in lines:
        print(line)
    failed = [l for l in lines if not l.startswith("ok ")]
    print(f"{len(lines) - len(failed)} shader programs linked, {len(failed)} failed")
    sys.exit(1 if failed else 0)


if __name__ == "__main__":
    main()
