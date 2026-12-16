// Guide utilisateur (D32) : convertit src/docs/guide/<langue>/*.md en une page HTML autonome par langue
// (GUIDE.fr.html, GUIDE.en.html) pour le paquet Windows. Aucune dépendance : un sous-ensemble de Markdown
// suffit au guide (titres, paragraphes, listes, tableaux, blocs de code, citations, liens, gras, code).
// La page n'a ni script ni ressource externe : elle s'ouvre hors ligne, dans n'importe quel navigateur.
//
// Usage : node build-guide.mjs <dossier de sortie>

import { mkdirSync, readFileSync, readdirSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const guideRoot = join(dirname(fileURLToPath(import.meta.url)), '..', 'docs', 'guide');

const LANGUAGES = {
  fr: { title: 'Guide de Nisaba', contents: 'Sommaire', other: 'en', otherLabel: 'English version' },
  en: { title: 'Nisaba guide', contents: 'Contents', other: 'fr', otherLabel: 'Version française' },
};

export function escapeHtml(text) {
  return text.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

/** Lien vers une autre page du guide (« 03-rapports.md ») : ancre de cette page dans le fichier unique. */
function resolveLink(href) {
  const page = /^(\d\d-[a-z-]+)\.md(#.*)?$/.exec(href);
  if (page) return `#${page[1]}`;
  return /^(https?:|mailto:|#)/.test(href) ? href : '#';
}

export function inline(text) {
  // Le code d'abord, mis de côté : rien n'est interprété à l'intérieur.
  const codes = [];
  let out = text.replace(/`([^`]+)`/g, (_, code) => {
    codes.push(`<code>${escapeHtml(code)}</code>`);
    return `\u0000${codes.length - 1}\u0000`;
  });
  out = escapeHtml(out)
    .replace(/\\\|/g, '|')
    .replace(/\[([^\]]+)\]\(([^)\s]+)\)/g, (_, label, href) => `<a href="${escapeHtml(resolveLink(href))}">${label}</a>`)
    .replace(/\*\*([^*]+)\*\*/g, '<strong>$1</strong>')
    .replace(/(^|[^*\w])\*([^*\s][^*]*)\*(?!\w)/g, '$1<em>$2</em>');
  return out.replace(/\u0000(\d+)\u0000/g, (_, i) => codes[Number(i)].replace(/\\\|/g, '|'));
}

function splitRow(line) {
  return line
    .trim()
    .replace(/^\|/, '')
    .replace(/\|$/, '')
    .split(/(?<!\\)\|/)
    .map((cell) => cell.trim());
}

/** Convertit une suite de lignes en blocs HTML. Les éléments de liste sont convertis récursivement. */
export function blocks(lines, slug = '') {
  const html = [];
  let i = 0;
  const isBlank = (line) => line.trim() === '';

  while (i < lines.length) {
    const line = lines[i];
    if (isBlank(line)) {
      i++;
      continue;
    }

    const fence = /^```(\w*)\s*$/.exec(line);
    if (fence) {
      const code = [];
      i++;
      while (i < lines.length && !/^```\s*$/.test(lines[i])) code.push(lines[i++]);
      i++;
      html.push(`<pre><code>${escapeHtml(code.join('\n'))}</code></pre>`);
      continue;
    }

    const heading = /^(#{1,3})\s+(.*)$/.exec(line);
    if (heading) {
      const level = heading[1].length;
      if (level === 1) html.push(`<h1 id="${slug}">${inline(heading[2])}</h1>`);
      else html.push(`<h${level}>${inline(heading[2])}</h${level}>`);
      i++;
      continue;
    }

    if (line.startsWith('|')) {
      const rows = [];
      while (i < lines.length && lines[i].startsWith('|')) rows.push(lines[i++]);
      const [head, , ...body] = rows;
      html.push(
        '<table><thead><tr>' +
          splitRow(head).map((c) => `<th>${inline(c)}</th>`).join('') +
          '</tr></thead><tbody>' +
          body.map((r) => '<tr>' + splitRow(r).map((c) => `<td>${inline(c)}</td>`).join('') + '</tr>').join('') +
          '</tbody></table>',
      );
      continue;
    }

    if (line.startsWith('>')) {
      const quote = [];
      while (i < lines.length && lines[i].startsWith('>')) quote.push(lines[i++].replace(/^>\s?/, ''));
      html.push(`<blockquote>${blocks(quote).join('')}</blockquote>`);
      continue;
    }

    const item = /^(\s*)([-*]|\d+\.)\s+/.exec(line);
    if (item && item[1].length === 0) {
      const ordered = /\d/.test(item[2]);
      const items = [];
      while (i < lines.length) {
        const start = /^([-*]|\d+\.)\s+(.*)$/.exec(lines[i]);
        if (!start || /\d/.test(start[1]) !== ordered) break;
        const content = [start[2]];
        i++;
        // Suite de l'élément : lignes indentées, lignes vides suivies d'une ligne indentée.
        while (i < lines.length && (/^\s+\S/.test(lines[i]) || (isBlank(lines[i]) && i + 1 < lines.length && /^\s+\S/.test(lines[i + 1])))) {
          content.push(lines[i].replace(/^ {1,4}/, ''));
          i++;
        }
        items.push(content);
        // Ligne vide entre deux éléments : la liste continue (sinon une liste numérotée repartirait de 1).
        let next = i;
        while (next < lines.length && isBlank(lines[next])) next++;
        const following = next < lines.length ? /^([-*]|\d+\.)\s+/.exec(lines[next]) : null;
        if (next > i && following && /\d/.test(following[1]) === ordered) i = next;
      }
      const rendered = items.map((content) => {
        const inner = blocks(content);
        // Élément d'une seule ligne : pas de paragraphe autour.
        return `<li>${inner.length === 1 && inner[0].startsWith('<p>') ? inner[0].slice(3, -4) : inner.join('')}</li>`;
      });
      html.push(ordered ? `<ol>${rendered.join('')}</ol>` : `<ul>${rendered.join('')}</ul>`);
      continue;
    }

    const paragraph = [];
    while (i < lines.length && !isBlank(lines[i]) && !/^(#{1,3}\s|```|\||>|[-*]\s|\d+\.\s)/.test(lines[i])) paragraph.push(lines[i++]);
    if (paragraph.length === 0) paragraph.push(lines[i++]);
    html.push(`<p>${inline(paragraph.join(' '))}</p>`);
  }

  return html;
}

export function pages(language) {
  const directory = join(guideRoot, language);
  return readdirSync(directory)
    .filter((name) => /^\d\d-[a-z-]+\.md$/.test(name))
    .sort()
    .map((name) => {
      const markdown = readFileSync(join(directory, name), 'utf8').replace(/\r\n/g, '\n');
      const slug = name.replace(/\.md$/, '');
      const title = /^#\s+(.*)$/m.exec(markdown)?.[1] ?? slug;
      return { slug, title, html: blocks(markdown.split('\n'), slug).join('\n') };
    });
}

const STYLE = `
:root { color-scheme: light dark; --text: #1d2130; --muted: #5d6488; --bg: #fbfbfd; --panel: #eef0f6; --accent: #3557c7; --border: #d8dbe6; }
@media (prefers-color-scheme: dark) { :root { --text: #e8ebf7; --muted: #8e96b8; --bg: #0a0d1f; --panel: #151a33; --accent: #7aa2ff; --border: #262c4a; } }
* { box-sizing: border-box; }
body { margin: 0; background: var(--bg); color: var(--text); font: 15px/1.6 'Segoe UI', system-ui, -apple-system, sans-serif; }
.layout { display: grid; grid-template-columns: 260px minmax(0, 1fr); max-width: 1180px; margin: 0 auto; }
nav { position: sticky; top: 0; align-self: start; height: 100vh; overflow: auto; padding: 32px 20px; border-right: 1px solid var(--border); }
nav h2 { margin: 0 0 12px; font-size: 13px; text-transform: uppercase; letter-spacing: .08em; color: var(--muted); }
nav ol { margin: 0 0 24px; padding-left: 20px; }
nav a { color: var(--text); text-decoration: none; } nav a:hover { color: var(--accent); }
main { padding: 32px 48px 80px; }
section { padding-bottom: 32px; border-bottom: 1px solid var(--border); margin-bottom: 32px; }
h1 { font-size: 28px; margin: 0 0 16px; } h2 { font-size: 20px; margin: 28px 0 8px; } h3 { font-size: 16px; }
a { color: var(--accent); }
code { font: 13px ui-monospace, Consolas, monospace; background: var(--panel); padding: 1px 5px; border-radius: 4px; }
pre { background: var(--panel); padding: 12px 16px; border-radius: 8px; overflow-x: auto; }
pre code { background: none; padding: 0; }
table { border-collapse: collapse; width: 100%; margin: 12px 0; font-size: 14px; display: block; overflow-x: auto; }
th, td { border: 1px solid var(--border); padding: 6px 10px; text-align: left; vertical-align: top; }
th { background: var(--panel); }
blockquote { margin: 12px 0; padding: 4px 16px; border-left: 4px solid var(--accent); background: var(--panel); }
@media (max-width: 800px) { .layout { display: block; } nav { position: static; height: auto; border-right: none; border-bottom: 1px solid var(--border); } main { padding: 24px 16px; } }
@media print { nav { display: none; } .layout { display: block; } }
`;

export function render(language) {
  const labels = LANGUAGES[language];
  const list = pages(language);
  const toc = list.map((p) => `<li><a href="#${p.slug}">${inline(p.title)}</a></li>`).join('');
  return `<!doctype html>
<html lang="${language}">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title>${labels.title}</title>
<style>${STYLE}</style>
</head>
<body>
<div class="layout">
<nav>
<h2>${labels.contents}</h2>
<ol>${toc}</ol>
<a href="GUIDE.${labels.other}.html">${labels.otherLabel}</a>
</nav>
<main>
${list.map((p) => `<section>\n${p.html}\n</section>`).join('\n')}
</main>
</div>
</body>
</html>
`;
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  const output = process.argv[2];
  if (!output) {
    console.error('Usage : node build-guide.mjs <dossier de sortie>');
    process.exit(2);
  }
  mkdirSync(output, { recursive: true });
  for (const language of Object.keys(LANGUAGES)) {
    writeFileSync(join(output, `GUIDE.${language}.html`), render(language), 'utf8');
    console.log(`GUIDE.${language}.html : ${pages(language).length} pages`);
  }
}
