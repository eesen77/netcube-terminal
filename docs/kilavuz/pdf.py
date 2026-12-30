"""Builds the user guide PDF: python docs/kilavuz/pdf.py  (needs Microsoft Edge and PyMuPDF)"""
import html, os, pathlib, re, shutil, subprocess, tempfile, time
import pymupdf

here = os.path.dirname(os.path.abspath(__file__))
out = os.path.join(here, '..', 'NetcubeTerm-Kullanim-Kilavuzu.pdf')
edge = r'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
source = open(os.path.join(here, 'index.html'), encoding='utf-8').read()
chapters = [(i, html.unescape(t)) for i, t in re.findall(r'<h2 id="(\w+)">(.*?)</h2>', source)]

def build(pages):
    toc = ''.join(f'<li><a href="#{i}"><span>{html.escape(t)}</span><span>{pages.get(i, "0")}</span></a></li>' for i, t in chapters)
    page = os.path.join(here, '_pdf.html')
    try:
        with open(page, 'w', encoding='utf-8') as f: f.write(source.replace('<!--IC-->', toc))
        with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as profile:
            made = os.path.join(profile, 'made.pdf')
            subprocess.run([edge, '--headless=new', '--disable-gpu', '--no-first-run', '--user-data-dir=' + os.path.join(profile, 'edge'), '--no-pdf-header-footer', '--print-to-pdf=' + made, pathlib.Path(page).as_uri()],
                           timeout=40, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
            for _ in range(100):  # Edge may return before the file is written
                if os.path.exists(made) and open(made, 'rb').read()[-8:].strip().endswith(b'%%EOF'): break
                time.sleep(0.2)
            shutil.copyfile(made, out)
    finally: os.remove(page)
    doc = pymupdf.open(out)
    return doc.page_count, {i: next(n for n, p in enumerate(doc, 1) if n > 2 and t in p.get_text()) for i, t in chapters}

_, found = build({})
count, again = build(found)
assert found == again
print(count, 'pages', found)
