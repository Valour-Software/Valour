# Browser regression

These tests run real browsers against a local QA server: Villages, the sidebar,
end-to-end encryption, and local media. This guide also covers the isolated C#
regression runner. Chromium is the default browser; the Villages mobile and
responsive suites also support WebKit. The scripts reject non-local server URLs.

Install Playwright in your test environment and either install its Chromium
browser or provide `BROWSER_EXECUTABLE`. If Playwright is installed outside this
repository, point `PLAYWRIGHT_MODULE` to its `index.mjs`.

## Villages

Use a dedicated planet with the default village seed, named `Village Release QA`
(or set `VILLAGE_QA_PLANET`). The owner account must manage that village. The
guest account must already belong to the planet and must not own its Town Hall
or have ManageVillage permission.

```sh
export VILLAGE_QA_URL=http://localhost:5100
export VILLAGE_QA_EMAIL=owner@local.test
export VILLAGE_QA_PASSWORD='your local test password'
export VILLAGE_QA_GUEST_EMAIL=guest@local.test
export VILLAGE_QA_GUEST_PASSWORD='your local guest password'
node Valour/Tests/Browser/villages-rendering.mjs
python3 Tools/Villages/verify-library.py --interiors /path/to/moderninteriors-win \
  --reference-dir TestResults/village-browser/asset-review/references
node Valour/Tests/Browser/villages-library.mjs
node Valour/Tests/Browser/villages-release.mjs
node Valour/Tests/Browser/villages-presence.mjs
node Valour/Tests/Browser/villages-mobile.mjs
node Valour/Tests/Browser/villages-responsive.mjs
node Valour/Tests/Browser/villages-tileset-touch.mjs
node Valour/Tests/Browser/villages-navigation-touch.mjs
node Valour/Tests/Browser/sidebar-lifecycle.mjs
dotnet build Valour/BuildTools/CssBundler/CssBundler.csproj
node Valour/Tests/Browser/villages-css-bundle.mjs
```

The rendering suite serves only local fixture files and needs no account or
server. It uses the application renderer to check wall seams and captures a
complete furnished office plus every wall style at corners and junctions.
The library suite uses those private references to compare all 170 objects in
the application renderer at four scales (680 full-image comparisons). It also
uses the real tileset editor runtime to accept the complete glass cabinet and
reject the cropped-header and out-of-bounds regressions. Source references,
contact sheets and generated atlases stay outside Git. The desktop suite places,
persists and erases both bookcases, the glass cabinet, all three desks and
kitchen/music furnishings through the builder, and checks their categories.

Run the server-connected scripts sequentially; a user's village presence is shared across that
user's open connections. Each script writes screenshots and JSON results under
`TestResults/village-browser`, or `VILLAGE_QA_OUTPUT` if supplied. The building
tests remove the objects they create and restore the tested floor cells.
The presence test sends a short QA message in the temporary outdoor room.

The desktop suite covers login, Places, office/house entry, zoom, connected room
perimeters, doorway erasure, catalog search, furniture placement and movement,
painting, persistence and camera panning. The presence suite uses separate
browser contexts and accounts, verifies remote names and chat text actually
reach the canvas, checks movement notifications and room-scoped occupancy,
checks guest edit rejection, and verifies disconnect cleanup. The mobile suite
uses an iPhone viewport and touch input in Chromium or WebKit to exercise sidebar
navigation, handheld movement, touch furnishing, exit and control switching.
The desktop suite also creates an outdoor building, enters its furnished home,
and archives the test building during cleanup.
The presence suite also grants a temporary manager role, checks that the open
village enables building, deletes the assigned role while its editor is open,
and checks both UI revocation and server rejection after a replacement role
reuses the same bit. Temporary roles are deleted during cleanup.

## Screen sizes and touch editing

`villages-responsive.mjs` covers 15 viewports: touch layouts at 320×568,
375×667, 390×844, 430×932, 568×320, 667×375, 844×390, 932×430, 768×1024 and
1024×768, plus desktop layouts at 650×800, 850×900, 1280×800, 1440×900 and
1920×1080. Desktop panes retain the application sidebar, so the narrowest village
and tileset panes are 420 pixels wide. It checks bounds and overlapping overlays,
opens Places and building details, enters/leaves a house, searches and selects
furniture, reaches the last category and all six build tools, and checks handheld
controls. Staff template controls and tileset forms/exports must remain reachable.
Touch profiles use taps for navigation and controls, including the staff menu;
desktop profiles use mouse clicks. The matrix does not publish a template or
save any tileset changes.

The responsive and mobile suites also accept `VILLAGE_QA_BROWSER=webkit` after
installing Playwright's WebKit browser. Set `VILLAGE_QA_OUTPUT` to keep evidence
from each engine separately. These are browser emulations, not physical iPhone
or Android device tests. `VILLAGE_QA_GROUP=touch` or `desktop` restricts the matrix
when investigating a failure.

`villages-tileset-touch.mjs` serves the actual editor module and private atlas in
a local browser fixture. Real touch events verify rectangle selection, pinch
zoom, two-finger panning, cancellation and release outside the canvas; mouse
selection must still work. It needs no account or server. The CSS bundler suite
builds a temporary stylesheet with combined and nested container conditions and
checks their actual computed styles above and below the breakpoint. It also
checks quoted values and strings and deterministic output. This catches release
minification that silently turns valid responsive rules into invalid CSS.

`villages-navigation-touch.mjs` exercises the actual sidebar module and long-press
adapter with touch events. A rightward swipe that starts anywhere in the main
layout opens the sidebar once horizontal travel clearly dominates. The suite checks
that a slow swipe produces no long press, click or chat scroll, and that leftward
reply swipes, diagonal and vertical scrolling, horizontal scrollers, canvases,
buttons, editable text, overlays and the desktop layout keep their own gestures.
It also covers multi-finger cancellation, rotation and disposal. It uses a local
fixture and no account.
Native buttons in the application navigation are essential: a mouse click in a
mobile viewport can pass while a WebKit touch on a delegated non-button fails.

`sidebar-lifecycle.mjs` holds the sidebar module import while an internal route
change removes the app view. Returning must create a working sidebar, and five
Village close/reopen cycles must leave no disposed-reference or rendering errors.
It supports Chromium and WebKit and checks console rendering errors as well as
uncaught page errors. `SidebarLifecycleTests` additionally schedules disposal
during storage, import and instance initialization and verifies reference cleanup.

## Open issue regressions

`profile-color-pickers.mjs` verifies saved swatches and editor values with the
actual Pickr library, including reopening and user edits. Run it with
`node Valour/Tests/Browser/profile-color-pickers.mjs`. Set `PICKR_SCRIPT` to a local
copy of the library to avoid downloading it during the test.

`open-issue-regressions.mjs` uses local browser fixtures to check pasted-file
ownership, blob previews, multipart uploads, and tab geometry at 24 combinations
of pane width and tab count. Chromium also sends real touch input through the
long-press event adapter. The fixtures load the application's JavaScript and tab CSS.
The C# `OpenIssueRegressionTests` check generated Blazor event handlers and tab
styles, while `OpenIssueApiRegressionTests` exercise MFA rotation and native
upload CORS through an isolated server.

```sh
node Valour/Tests/Browser/open-issue-regressions.mjs
BROWSER_ENGINE=firefox node Valour/Tests/Browser/open-issue-regressions.mjs
```

These fixtures do not run the native Android or Windows host. Verify uploads and
profile long-press on those hosts before a native release.

## End-to-end encryption

`e2ee-device-linking.mjs` drives the real encryption UI with two local accounts
and a second login session that stands in for another device. Both accounts must
be verified and must not have signed in to the app before, because the test starts
from the recovery code shown at the first login. The script refuses accounts that
already have keys. It adds the accounts as friends and opens a direct chat through
the API.

```sh
export E2EE_QA_URL=http://localhost:5100
export E2EE_QA_EMAIL=alice@local.test
export E2EE_QA_PASSWORD='your local test password'
export E2EE_QA_GUEST_EMAIL=bob@local.test
export E2EE_QA_GUEST_PASSWORD='your local guest password'
node Valour/Tests/Browser/e2ee-device-linking.mjs
```

The test checks that the first login sets up encryption, shows a recovery
code of the length advertised by the instance's encryption mode, and lets the
person save it later. It sends a direct message, which
creates the chat's first key, and checks that the recipient can read it. It then
signs in on the second session and links it the way a device without a camera
does: the first session opens Settings, then Encryption, then Link a device, and
the second session types the 16-character code shown under the QR code. The
first session approves, and the test checks that the new device can read the
earlier message. Finally it checks that the server's message API does not return
the text. Screenshots are written to `TestResults/e2ee-browser`, or
`E2EE_QA_OUTPUT` if supplied. Scanning QR codes needs a camera and is not
covered. A scanned code carries the same secret as the typed code, and both
directions share the approval and the approval proof check, which the SDK tests
in `E2eeLiveTests` cover.

`notification-previews.mjs` checks that push notifications show decrypted text.
It needs two fresh accounts like the device linking test and uses the same
variables. The recipient reads a direct chat, and the test checks that the app
kept the chat's content key in IndexedDB. The sender then posts a message with
bold text and a spoiler. Use full Chromium in headless mode for this test.
The headless shell cannot grant notification permission to the worker.
The test delivers the original classical envelope or the compact hybrid
preview to the recipient's service worker through the DevTools protocol and checks
that the notification shows `lunch at noon? (spoiler)`. Pushes without an
envelope, or naming another channel, must keep the server's body.

```sh
node Valour/Tests/Browser/notification-previews.mjs
```

The test uses full Chromium in headless mode (`channel: 'chromium'`), because
the headless shell never grants service workers notification permission. It
does not cover delivery through a real push service or the Android app, whose
decryption shares the SDK code covered by `NotificationPreviewTests`.

## Local media regression

With an isolated LiveKit server running on localhost, configure the QA server's
`Voice` section with `Provider: livekit`, `LiveKitUrl: ws://localhost:7880`,
`LiveKitApiUrl: http://localhost:7880`, and the matching `LiveKitApiKey` and
`LiveKitApiSecret`. Use development credentials, never production credentials.
The instance manifest must advertise that local endpoint. Then run:

```sh
node Valour/Tests/Browser/villages-media.mjs
VILLAGE_QA_MEDIA_MOBILE=1 VILLAGE_QA_OUTPUT=TestResults/village-browser/media-mobile \
  node Valour/Tests/Browser/villages-media.mjs
```

This uses the same two QA accounts and rejects remote SFU endpoints. Chromium
supplies synthetic microphone and camera devices. Screen acquisition supplies
an animated canvas stream, so no desktop or personal window is captured. The
application's SDK, server token routes, SFU, WebRTC and video elements are real.
Assertions cover received audio packets and decoded camera frames, remote mute
state, spatial audio routing, screen sharing in grid/focus/full-screen views
(including recovery to the full 640 × 360 source resolution),
room transitions, the last participant's waiting state, and capture/connection
cleanup. Results include media byte/frame counts and screenshots.

The mobile variant gives the guest touch input and checks mute/unmute, place
details during a call, and 20 expanded/minimized call layouts across 375×667,
390×844, 568×320, 844×390 and 768×1024 with both control modes. It checks panel
bounds, overlaps and every handheld button's hit target while media is active.
Run the browser media suite separately from the C# live-provider suite: provider
tests and their background cleanup services must not share an active SFU with
browser participants.

The local QA configuration must use a disposable PostgreSQL database and Redis
database. Never run this suite against a personal planet with valuable edits.

## Isolated C# regression

Build the test project, then use the local-only runner with a private QA config:

```sh
dotnet build Valour/Tests/Valour.Tests.csproj
python3 Tools/Villages/run-local-tests.py --config /private/path/appsettings.json
python3 Tools/Villages/run-local-tests.py --config /private/path/appsettings.json --full
```

The runner rejects non-loopback database and Redis endpoints, requires a dedicated
test/QA database name, copies all binaries and configuration to a temporary
directory, explicitly overrides data-service environment settings, and disables
Sentry and uses temporary filesystem media storage. The server also never reports
to Sentry when it runs in the Development environment, which is the default for
the integration test host and for `dotnet run`. Its default filter runs
Villages and ID generation regressions; `--filter`
selects other tests and `--serial` serializes test collections if needed.

`ConfigLoader` resolves `appsettings.json` beside the executable. Changing only
the working directory does not isolate a server. **Do not symlink test binaries:**
xUnit v3 launches the native `Valour.Tests` apphost, which can resolve settings
beside the original binary even when the test DLL was copied. For a published
server, replace the published `appsettings.json` with the private local config
after every publish and before starting it. Confirm both hosts use the intended
local data services. `TEST_DB_*` variables alone do not override Redis.

For encryption changes, run the following against a private QA configuration
with `E2ee:PostQuantumEnabled` set to false and again with it set to true.
The clients read the instance manifest before login. The hybrid run covers
migration from a classical login, recovery code replacement, device removal,
history access and the push size limit. Keep the same data protection key
when reusing an isolated test database.

```sh
python3 Tools/Villages/run-local-tests.py --config /private/path/appsettings.json --serial \
  --filter 'FullyQualifiedName~Valour.Tests.Apis.E2ee|FullyQualifiedName~PlanetPrivacyLiveTests|FullyQualifiedName~NotificationPreviewLiveTests'
```

Run the [wire contract tests](../../../Docs/ClientCompatibility.md) directly
from the checkout. They locate the baseline relative to the test assembly.

Real-device microphone/camera/screen-share interoperability remains a separate
release check. The synthetic local media suite does not substitute for a
two-person call through the configured production media provider or an iOS
Safari device test.

## Default template and doorway regression

`villages-atlas-protection.mjs` uses the same local staff account to verify the
published binary, the missing readable PNG endpoint, decoded byte integrity,
desktop and touch-phone furniture previews, interiors and staff library exports.
Run it in Chromium and with `BROWSER_ENGINE=webkit`. It writes private evidence to
`TestResults/village-browser/atlas-protection-<engine>`. The library pixel suite
also decodes the protected atlas before comparing whole objects with their source
references, and supports the same browser-engine setting. Build first to generate
`library-atlas.vtex.bin`.

Run `villages-template.mjs` with the same local account/environment variables as
the release suite. The account must be staff and manage the review village. This
suite publishes that local village as the shared draft, opens it through Edit &
preview, then checks source-sheet and named-asset navigation and exports/imports
its packed atlas. It checks each exported PNG fingerprint and compares every
browser-rendered pixel, including alpha, after the round trip; PNG encoders can
normalize invisible RGB and semi-transparent channel rounding. Footprints,
placement layers and supporting surfaces must also survive. Evidence is written under
`TestResults/village-browser/template`.

Use `Tools/Villages/run-local-server.py --config /private/path/appsettings.json
--publish` for the review server. Stop another review server before invoking
it. It validates local endpoints before publishing, rejects inherited configuration
overrides, and restores the local config in a finally block before any startup.
`--publish-only` builds without starting.
