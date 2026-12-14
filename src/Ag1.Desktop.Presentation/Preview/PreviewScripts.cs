namespace Ag1.Desktop.Presentation.Preview;

/// <summary>
/// The JavaScript the preview runs in its page to read it (plan revision 167): the visible text with facts of each canvas, a tree of the
/// elements with a role, and the model's own script, wrapped. Each reads; none changes the page, and none needs a user's gesture.
/// </summary>
public static class PreviewScripts
{
    /// <summary>The most characters of visible text read.</summary>
    public const int MostText = 40_000;

    /// <summary>
    /// The page's title, address and visible text, and for each of its first eight canvases: its size, how much of it is drawn in which
    /// colours, and the box its drawing fills, read from a small copy so that nothing of the page's own canvas changes.
    /// </summary>
    public const string Text = """
        (() => {
          const most = 40000;
          const text = document.body ? document.body.innerText : '';
          const canvases = Array.from(document.querySelectorAll('canvas')).slice(0, 8).map((c) => {
            const r = c.getBoundingClientRect();
            const fact = { id: c.id || null, width: c.width, height: c.height, shownWidth: Math.round(r.width), shownHeight: Math.round(r.height) };
            try {
              const w = Math.max(1, Math.min(c.width, 160)), h = Math.max(1, Math.min(c.height, 160));
              const copy = document.createElement('canvas');
              copy.width = w; copy.height = h;
              const g = copy.getContext('2d', { willReadFrequently: true });
              g.drawImage(c, 0, 0, w, h);
              const d = g.getImageData(0, 0, w, h).data;
              const counts = new Map();
              let x0 = w, y0 = h, x1 = -1, y1 = -1;
              for (let y = 0; y < h; y++) {
                for (let x = 0; x < w; x++) {
                  const i = (y * w + x) * 4;
                  const key = d[i + 3] < 16 ? 'transparent' : '#' + [d[i], d[i + 1], d[i + 2]].map((v) => (v & 0xf0).toString(16).padStart(2, '0')).join('');
                  counts.set(key, (counts.get(key) || 0) + 1);
                  if (Math.abs(d[i] - d[0]) + Math.abs(d[i + 1] - d[1]) + Math.abs(d[i + 2] - d[2]) + Math.abs(d[i + 3] - d[3]) > 24) {
                    x0 = Math.min(x0, x); y0 = Math.min(y0, y); x1 = Math.max(x1, x); y1 = Math.max(y1, y);
                  }
                }
              }
              fact.colours = Array.from(counts.entries()).sort((a, b) => b[1] - a[1]).slice(0, 5).map(([k, n]) => [k, Math.round(n * 100 / (w * h))]);
              fact.box = x1 < 0 ? null : [Math.round(x0 * c.width / w), Math.round(y0 * c.height / h), Math.round((x1 + 1) * c.width / w), Math.round((y1 + 1) * c.height / h)];
            } catch (e) {
              fact.error = String((e && e.message) || e);
            }
            return fact;
          });
          return { title: document.title, url: location.href, text: text.length > most ? text.slice(0, most) : text, cut: Math.max(0, text.length - most), canvases };
        })()
        """;

    /// <summary>The elements with a role, indented by nesting: role, name, id, value or state, at most 400 lines.</summary>
    public const string Tree = """
        (() => {
          const lines = [];
          const most = 400;
          const implicit = { A: 'link', BUTTON: 'button', SELECT: 'combobox', TEXTAREA: 'textbox', H1: 'heading', H2: 'heading', H3: 'heading', H4: 'heading', H5: 'heading', H6: 'heading', IMG: 'img', NAV: 'navigation', MAIN: 'main', HEADER: 'banner', FOOTER: 'contentinfo', FORM: 'form', UL: 'list', OL: 'list', LI: 'listitem', TABLE: 'table', TR: 'row', TD: 'cell', TH: 'columnheader', DIALOG: 'dialog', CANVAS: 'canvas', LABEL: 'label', P: 'paragraph', SECTION: 'region', ARTICLE: 'article', PROGRESS: 'progressbar' };
          const inputs = { checkbox: 'checkbox', radio: 'radio', range: 'slider', button: 'button', submit: 'button', reset: 'button', number: 'spinbutton' };
          const fields = ['INPUT', 'SELECT', 'TEXTAREA'];
          const roleOf = (e) => e.getAttribute('role') || (e.tagName === 'INPUT' ? (inputs[e.type] || 'textbox') : implicit[e.tagName]) || null;
          const nameOf = (e) => {
            const given = e.getAttribute('aria-label') || e.getAttribute('alt') || e.getAttribute('title') || (e.labels && e.labels[0] && e.labels[0].innerText) || e.getAttribute('placeholder') || '';
            return (given || (fields.includes(e.tagName) ? '' : (e.innerText || ''))).replace(/\s+/g, ' ').trim().slice(0, 80);
          };
          const hidden = (e) => { const s = getComputedStyle(e); return s.display === 'none' || s.visibility === 'hidden' || e.hidden || e.getAttribute('aria-hidden') === 'true'; };
          const walk = (e, depth) => {
            if (lines.length >= most || hidden(e)) return;
            const role = roleOf(e);
            let next = depth;
            if (role) {
              let line = '  '.repeat(depth) + role;
              const name = nameOf(e);
              if (name) line += ' "' + name + '"';
              if (e.id) line += ' #' + e.id;
              if (e.type === 'checkbox' || e.type === 'radio') line += e.checked ? ' checked' : ' unchecked';
              else if (fields.includes(e.tagName)) line += ' value="' + String(e.value).slice(0, 80) + '"';
              if (e.disabled) line += ' disabled';
              if (/^H[1-6]$/.test(e.tagName)) line += ' level ' + e.tagName[1];
              if (e === document.activeElement) line += ' focused';
              lines.push(line);
              next = depth + 1;
            }
            for (const child of e.children) walk(child, next);
          };
          if (document.body) walk(document.body, 0);
          return (lines.length ? lines.join('\n') : '(no element with a role)') + (lines.length >= most ? '\n[cut at ' + most + ' lines]' : '');
        })()
        """;

    /// <summary>
    /// The model's <paramref name="code"/>, run once in an async function so that it may await and its value comes back: as one expression
    /// whose value is returned when it parses as one, otherwise as the function's body, which returns what its own <c>return</c> gives
    /// (2026-12-10). Which it is the page's JavaScript parser decides, by compiling, before anything runs; the code is passed as a string,
    /// so nothing of it is read as part of the wrapper. The keyword test this replaces took <c>document.title;</c> or an expression
    /// that names a <c>returnValue</c> for a body, and returned nothing.
    /// </summary>
    public static string Script(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return "(async () => {\n"
            + "const AsyncFunction = (async () => {}).constructor;\n"
            + "let run;\n"
            + "try { run = new AsyncFunction('return (\\n' + " + Literal(code.Trim().TrimEnd(';').TrimEnd()) + " + '\\n);'); }\n"
            + "catch (e) { if (!(e instanceof SyntaxError)) throw e; run = new AsyncFunction(" + Literal(code) + "); }\n"
            + "return await run();\n"
            + "})()";
    }

    /// <summary><paramref name="text"/> as a JavaScript string literal: a JSON string, every character that could end it escaped.</summary>
    public static string Literal(string text)
    {
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new System.Text.Json.Utf8JsonWriter(buffer))
        {
            writer.WriteStringValue(text);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.WrittenSpan);
    }
}
