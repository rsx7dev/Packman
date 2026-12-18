# Packman website

The landing page for Packman: one static page, no build step and no dependencies.

| File | What it is |
|---|---|
| `index.html` | The page |
| `styles.css` | Styles; the colours and fonts mirror the app's dark and light themes |
| `script.js` | The recording, the animated panel, the theme switch and the download button |
| `demo.css`, `demo.js` | The live demo at the top of the page |
| `assets/shots/` | Screenshots as WebP and the editor recording as WebM and MP4, in a dark and a light version |
| `assets/fonts/` | The app's own fonts as WOFF2, with their OFL licenses |

## Preview it

```bash
python3 -m http.server 8080 --directory site
```

Then open `http://localhost:8080`.

## Publish it

**GitHub Pages.** In the repository, open Settings ▸ Pages and set **Source** to **GitHub Actions**.
After that the `website` workflow publishes `site/` on every push to `main` that changes it.

**Your own server.** Copy the contents of `site/` to any static web host. All paths are relative, so
it works at a domain root or in a subfolder. Change the `og:image` address in `index.html` to the
new location, because link previews need a full address.

## The download button

The button links to the newest
[GitHub Release](https://github.com/rsx7dev/Packman/releases) and, when the page loads, asks GitHub
for that release so it can show the version, file name and size. While no release exists it says so
and points to the source instead.

To serve the zip from somewhere else, set `DOWNLOAD_URL` at the top of `script.js`. Keep the
`.sha256` file beside the zip wherever it is hosted.

## The live demo

The window at the top of the page is not a screenshot. It is a small copy of the app written for
the page, with made-up data: visitors can generate a package from a sample installer, run a
simulated remote test, configure, publish and browse sample applications. Nothing leaves the page.

All of it is in `demo.js`: the sample installers, groups, devices and applications are lists at the
top of the file, and each page of the demo is one function that returns its markup. `demo.css`
holds its styles, every class starting with `d-`, and takes its colours from `styles.css`. It is a
simplified copy, so when a screen in the app changes, change the matching function here by hand.

## Screenshots, recordings and illustrations

The screenshots show sample data (Contoso Reader 4.2.0), never a live tenant. To refresh one,
capture the screen on Windows at 1440 px wide in both themes and save it as WebP under
`assets/shots/` with the same name, ending in `-dark.webp` or `-light.webp`.

The editor panel is a real recording: `editor-dark` and `editor-light`, each as `.webm`, `.mp4`
and a `.webp` poster, 1440 x 860. The page plays it muted and looping while it is on screen, and
swaps the files with the theme the same way it swaps the screenshots. To refresh it, record the
window in both themes and replace those six files.

The remote test panel is still marked "Illustration": it is an animation drawn for the page,
because no capture of that screen exists yet. To replace it with a real recording, put a muted,
looping `<video data-clip="name">` (WebM and MP4 sources, with a `poster` image) inside a
`<figure class="window">` in place of the `<figure class="panel">`, and name the files
`name-dark` and `name-light`.
