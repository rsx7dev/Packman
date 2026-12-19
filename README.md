# Packman website

The landing page for Packman: one static page, no build step and no dependencies.

| File | What it is |
|---|---|
| `index.html` | The page |
| `styles.css` | Styles; the colours and fonts mirror the app's dark and light themes |
| `script.js` | The recordings, the theme switch and the download button |
| `assets/shots/` | Screenshots as WebP and the recordings as WebM and MP4, in a dark and a light version |
| `assets/fonts/` | The app's own fonts as WOFF2, with their OFL licenses |
| `assets/logo.svg` | The logo. The readme on `main` shows its own copy, `docs/images/logo.svg`; change both together |

## Preview it

```bash
python3 -m http.server 8080
```

Then open `http://localhost:8080`.

## Publish it

**GitHub Pages.** This branch, `gh-pages`, holds only the website. In the repository, Settings ▸
Pages is set to **Deploy from a branch**, `gh-pages`, folder `/ (root)`, so every push to this
branch publishes the page. The application's source is on `main`.

**Your own server.** Copy the contents of this branch to any static web host. All paths are relative, so
it works at a domain root or in a subfolder. Change the `og:image` address in `index.html` to the
new location, because link previews need a full address.

## The download button

The button links to the newest
[GitHub Release](https://github.com/rsx7dev/Packman/releases) and, when the page loads, asks GitHub
for that release so it can show the version, file name and size. While no release exists it says so
and points to the source instead.

To serve the zip from somewhere else, set `DOWNLOAD_URL` at the top of `script.js`. Keep the
`.sha256` file beside the zip wherever it is hosted.

## Screenshots and recordings

The screenshots show sample data (Contoso Reader 4.2.0), never a live tenant. To refresh one,
capture the screen on Windows at 1440 px wide in both themes and save it as WebP under
`assets/shots/` with the same name, ending in `-dark.webp` or `-light.webp`.

The How to section uses real recordings of the app: `create`, `editor`, `configure` and `upgrade`, each in a `-dark` and a `-light` version, as `.webm`, `.mp4` and a `.webp` poster,
1440 x 860. The page plays them muted and looping while they are on screen, and swaps the files
with the theme the same way it swaps the screenshots. To refresh one, record the window in both
themes and replace its six files.
