# Changelog

User-facing changes per release. The release workflow copies the section of the
tagged version into the GitHub release and into the plugin catalog entry, so a
new version needs its `## vX.Y.Z.W` section here before the tag is pushed.

## v0.6.0.0

- New: several trailers per item. If a YouTube video is not available, the next trailer plays instead. A button switches between them (#22).
- New: start previews with a small trailer button on the card instead of the whole card (#23).
- New: subtitles for local trailers. Language and mode follow the user's Jellyfin profile, and a button turns them on and off (#29).
- New: the preview shows the title with a link to the details page, and a button to close it. Seasons include the name of their series (#30).
- New: click the picture to pause, double-click for fullscreen. While you point at the preview, Space, M, F, N, C and the arrow keys work too.
- New: if the browser blocks sound, the preview shows a "Click for sound" button.
- New: settings to turn previews on per type (movies, series, seasons) and to skip the first seconds of a trailer.
- New: the trailer pauses while the browser tab is in the background.
- New: button labels and messages in German, French and Spanish. They follow the language of Jellyfin.
- Changed: the settings page is sorted into sections, shows whether the plugin is running, and can restore the default settings.
- Changed: saved settings apply after a normal page reload. Clearing the browser cache is no longer needed.
- Changed: trailers start faster, because they are looked up while the hover delay is still running.
- Changed: a manual size can be up to 1920x1080, and a preview never gets larger than the window.
- Fixed: trailer details can only be read by logged-in users with access to the item, and no longer include the file path on the server.
- Fixed: leaving fullscreen no longer closes the preview.
- Fixed: an opacity like 0.85 is no longer rounded.
- Fixed: a setting outside its range no longer turns all previews off. The nearest allowed value is used.
- Fixed: the settings page now says so if the script could not be added to the web client, and why.

## v0.5.0.0

- New: trailer previews on season cards. A season plays its own trailer if there is a local file for it (#28).
- New: "Use the Series Trailer for Seasons". A season without its own trailer plays the one of its series. On by default (#28).
- Fixed: the Halo blur follows the preview while you drag or resize it. It used to stay at the old spot until you scrolled.
- Fixed: clicking or hovering the picture of a local trailer no longer goes through to the card underneath, which closed the preview and opened the details page. The control bar now also appears when you point at the picture.
- Fixed: resizing a preview in a bottom corner no longer pushes its controls off-screen. The bottom left corner stays in place.
- Fixed: a remembered position near the edge no longer puts a local trailer partly off-screen.
- Fixed: the seek bar no longer freezes after a click on its handle.
- Fixed: with preview audio off, unmuting a local trailer uses the configured volume instead of 100%.
- Fixed: fullscreen shows the whole picture of a local trailer instead of cropping it, and trailers no longer have rounded corners there.
- Fixed: progress bars no longer stay behind on cards.
- Fixed: a click on the move handle without dragging no longer pins the preview to its current position.
- Fixed: the settings page no longer ignores Save when a field hidden by the current mode has an invalid value.

## v0.4.2.0

- Fixed: clicking a card no longer starts its trailer a moment later. With a hover delay above two seconds the trailer used to play invisibly over the details page or the movie, with the page blurred (#27).
- Fixed: a running or pending preview closes when you navigate to another page or start playing a video.
- Fixed: a local trailer that fails to load no longer blocks every later preview. Direct play falls back to Jellyfin's remux once, then the preview closes with a message.
- Fixed: a YouTube trailer that is private, removed or not embeddable closes with "Trailer unavailable" instead of leaving YouTube's error page on screen.
- Fixed: the background blur stays on when one trailer replaces another.
- Fixed: without Persistent preview, the preview closes when Jellyfin redraws or removes its card.
- Fixed: the settings page keeps 0 for border radius, volume and opacity instead of resetting it to the default.

## v0.4.1.0

- Fixed: local trailers the browser can play natively are served as-is, so the seek bar works. Other files still go through Jellyfin's remux, and the seek bar is hidden for them (#25).

## v0.4.0.0

- Jellyfin 12 support. The plugin now targets Jellyfin 12 and .NET 10; servers on 10.11 stay on v0.3.1.0 (#24).

## v0.3.1.0

- New: "Don't replace a playing trailer". A trailer that is playing is no longer swapped when the cursor passes over other cards (#23).

## v0.3.0.0

- New: Fix Position mode pins the preview to the center or a corner. Drag it to move it and drag the corner handle to resize it (#20).
- New: volume and mute set on the player are remembered per device.
- New: the control bar also works for local trailers.

## v0.2.9.1

- New: option to stop a trailer when it ends instead of looping.

## v0.2.9.0

- New: control bar with play/pause, seek, volume, mute and fullscreen (#18).
- Fixed: YouTube trailers play in HD.
- Fixed: black edges at the top and left of YouTube previews.

## v0.2.8.1

- Changed: default settings for new installs.

## v0.2.8.0

- New: Pin to Viewport keeps an anchored preview inside the window.
- Fixed: the preview closes when the window is resized.
- Fixed: Halo blur follows the preview when its size changes.

## v0.2.7.0

- New: Anchor to Card positioning and Persistent preview.
- New: Halo background blur.
- New: optional focus trigger for keyboard and D-pad navigation.
- Fixed: the preview is limited to 90% of the viewport.
- Fixed: hover only reacts to movie and series cards.

## v0.2.6.1

- Fixed: YouTube trailers autoplay on the first hover after a page load (#16).

## v0.2.6.0

- Fixed: Jellyfin's Back and Home buttons keep working after a trailer played (#15).
- Changed: the plugin turns itself off on touch devices.

## v0.2.5.0

- New: progress indicator on the card while the hover delay runs.

## v0.2.4.0

- New: optional theme video fallback when an item has no trailer (#14).
- Fixed: the page stayed unresponsive after a hover preview.

## v0.2.3.0

- New: trailers for series cards (#12).

## v0.2.2.0

- New: toast messages while a trailer loads and when none is found (#11).

## v0.2.1.1

- Fixed: hover listeners attach more reliably.

## v0.2.1.0

- New: volume control and YouTube quality setting.

## v0.2.0.1

- Fixed: race conditions that left previews behind.
- Fixed: script injection through the File Transformation plugin.

## v0.2.0.0

- Jellyfin 10.11 support.
- New: script injection through the File Transformation plugin, so the web directory is not modified.
- Fixed: trailer URLs behind a reverse proxy with a base path (#1).

## v0.1.1.0

- New: centered positioning and background blur.

## v0.1.0.0

- First stable release.
