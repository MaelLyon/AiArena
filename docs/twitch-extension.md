# Twitch extension (video overlay)

Four pages, Twitch's default names, all in one zip:

| Twitch format | Page | What it shows |
|---|---|---|
| Video - Fullscreen | `video_overlay.html` | Hover a player on the video: role card. Chat panel on a button. |
| Panel | `panel.html` | Players / Chat tabs; picking a player opens its card. |
| Video - Component | `video_component.html` | Same as panel; players and chat side by side when wide. |
| Mobile | `mobile.html` | Same as panel, sized for phones. |

The three companion pages are one adaptive app (`src/extension/Companion.tsx`): under 560 px
wide it uses tabs, above it splits. The game supplies `SeatCard`, `PlayerList` and `ChatLog`.

Overlay: viewers hover a player on the stream to read their role and what it does, and open the
whole conversation in a side panel they can scroll.

How it works: the overlay draws an invisible copy of the stream scene (`#/stream`) exactly
over the video, so it knows which seat is under the pointer. It reads the same live channel
as the stream (`/hubs/channel`), delayed by the video latency Twitch reports, so it never
shows what the video has not shown yet. Every game-specific part (hover card, chat) comes
from the game module (`SeatCard`, `ChatLog` in `web/src/games/<game>/`).

## Build

    cd web
    npm run build:extension

Produces `web/ai-arena-extension.zip` (files at the root of the zip). The server address is in
`web/.env.extension` (`VITE_API_BASE`, HTTPS only: Twitch refuses plain HTTP).

## Twitch developer console (dev.twitch.tv/console/extensions)

1. Create an extension (two-factor authentication must be on). Type: **Video - Fullscreen**.
2. Asset Hosting, version 0.0.1: tick Video - Fullscreen, Panel, Video - Component and Mobile.
   Keep the default paths: `video_overlay.html`, `panel.html`, `video_component.html`,
   `mobile.html`. Panel height: 500. Testing base URI: not needed (test with Hosted Test).
   Mobile needs the privacy notice URL (Version Details):
   `https://191-45-5-129.sslip.io/privacy.html`
3. Capabilities:
   - Allowlist for URL fetching domains: `https://191-45-5-129.sslip.io`
   - (SignalR WebSocket goes to `wss://191-45-5-129.sslip.io`, same host.)
4. Files: upload `ai-arena-extension.zip`, then move the version to **Hosted Test**.
5. On the channel: Creator dashboard > Extensions > My extensions > activate it as an overlay.

Only the owner and allowlisted testers see a Hosted Test version. Making it public needs
Twitch's review.

## Server

The server allows the extension's origin (`https://<client-id>.ext-twitch.tv`) to read the
public API and the channel hub (CORS policy `twitch-extension` in `Program.cs`). The admin
endpoints stay out of reach: the policy does not allow the admin token header.
