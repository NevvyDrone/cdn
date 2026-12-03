# cdn

Pictures NevvyDrone's VRChat worlds load at runtime, served by GitHub Pages at **https://nevvydrone.github.io/cdn/**.
`*.github.io` is on VRChat's trusted list for image and string loading, so they load for everyone with no settings changed.

## Adding remote ads to another world

Everything needed is here:

1. **The script:** `unity/RemoteAdBoard.cs` (UdonSharp, standalone: it needs nothing else from any world). Copy it into the
   world's scripts and add it to whatever registers UdonSharp program assets.
2. **Set it up on a board** (by hand or in the world's wizard):
   - `configUrl` = `https://nevvydrone.github.io/cdn/ads.json`
   - `slotUrls` = 12 entries, `https://nevvydrone.github.io/cdn/ads/1.png` to `.../ads/12.png`
     (VRChat can't build a URL at runtime, so these must be baked into the world; 12 leaves room to grow)
   - `screens` = the renderer(s) showing the ad. Their material's `_MainTex` is replaced while a downloaded ad shows; give the
     material a baked picture as the fallback for when the download can't happen.
   - `worldKey` = a short name for this world, then add it under `"worlds"` in `ads.json`.
   - `defaultSeconds` = 30
3. **The board's face is 2:3.** Ads are 1024 x 1536 PNGs (VRChat's limit is 2048 x 2048).

Worlds using it (their `worldKey`):
- NevvyLemonade: `nevvylemonade` (the billboard by the spawn)

## Changing what shows (no world re-upload)

- Put ads in `ads/` as `1.png` ... `12.png`.
- Edit `ads.json`:
  ```json
  {
    "seconds": 30,
    "slots": [1, 2],
    "worlds": {
      "nevvylemonade": { "seconds": 30, "slots": [1, 2] }
    }
  }
  ```
  A world uses its own entry under `"worlds"` if it has one, otherwise the top level. `"slots": []` shows only the world's baked
  picture. Seconds below 10 are raised to 10.
- Players see changes the next time they join (or a few minutes later: GitHub Pages caches for up to ~10 minutes).

## Limits

- VRChat loads one image or string every 5 seconds per world, so keep ads at 10+ seconds each.
- GitHub Pages: site under 1 GB, soft limit 100 GB bandwidth a month. An ad is ~100 KB.
- Not a shop: no checkout pages here (GitHub Pages isn't for running a business). Sales stay on Jinxxy, Ko-fi and VRChat.

`billboard.png` is the first test image (kept so its link still works).

## The museum (gallery pictures and labels)

Script: `unity/RemoteGallery.cs` (UdonSharp, standalone). One slot per canvas, each with a fixed address; `museum.json` says
which slots are hung and what their labels say. Pictures load when a player walks into the gallery (one every 5 seconds) and
are freed a minute after they leave. A slot that is not listed keeps whatever the world has on that canvas.

- Pictures: `museum/1.png` ... `museum/10.png` (2048 x 2048 at most; about 1024 on the long side is plenty).
- NevvyLemonade's canvases: slots 1-6 are portrait, 1.10 x 1.40 m (11:14, e.g. 880 x 1120); slots 7-10 are landscape,
  1.30 x 1.00 m (13:10, e.g. 1040 x 800). A picture of another shape is stretched to fit.
- Labels, in `museum.json`:
  ```json
  { "worlds": { "nevvylemonade": { "exhibits": [
      { "slot": 1, "title": "Morning on the river", "by": "A friend", "text": "Oil on canvas, 1998." }
  ] } } }
  ```
  `title`, `by` and `text` are each optional. To take a picture down, remove its entry.
- In another world: set `configUrl` to `https://nevvydrone.github.io/cdn/museum.json`, `slotUrls` to the slot addresses,
  `canvases` to the renderers (same order), `centre` to the middle of the room, and `worldKey` to that world's name here.
