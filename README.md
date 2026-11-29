# Connected Display Input Selector

A Windows 10/11 desktop and system-tray app for switching a selected physical monitor's configured inputs using DDC/CI. Its bundled HTML/CSS interface runs in WebView2, hosted by a C# Windows Forms app with native Windows DDC/CI APIs; published for **x64 and ARM64**. It runs without administrator privileges. The application executable, window, taskbar, and tray use an original video-monitor icon.

The app, executable metadata, shortcuts, installer and release packages use **Connected Display Input Selector** branding. The app executable is `ConnectedDisplayInputSelector.exe`.

## Working Odyssey input mapping

Samsung identifies **LS49DG934SNXGO** as the **49-inch Odyssey OLED G9 G93SD**. The owner supplied another working app and confirmed that all three of its input buttons switch their monitor successfully. Static inspection of that executable (without running it) established these VCP `0x60` writes:

| Input | Working write value |
| --- | --- |
| DisplayPort | `0x0F` (15) |
| HDMI, full-size | `0x05` (5) |
| Micro HDMI | `0x06` (6) |

The app loads these values automatically for the exact Windows model ID `SAM773D`, even offline, whenever that monitor is selected. This built-in default takes precedence over previously saved mappings without deleting them. It is not automatically applied to other Samsung models.

This mapping is owner-confirmed for their setup, not a Samsung-published guarantee for every G93SD, firmware revision, or another monitor. The official product/support pages do not provide the mapping. Do not infer write values from current-input reads or capabilities, which can be misleading on Samsung monitors.

## Run

Download **ConnectedDisplayInputSelector-Setup-VERSION.exe** from [Releases](https://github.com/jeffstrasser/odyssey-input-switcher/releases) for a guided installation. One installer supports both x64 and ARM64 Windows and selects the native app automatically (Windows 10 version 1809 or later / Windows 11). New installs use `%LOCALAPPDATA%\Programs\Connected Display Input Selector`, without administrator rights, and add a Start menu shortcut plus an optional desktop shortcut. Uninstall from Windows **Installed apps**. Stop the app before installing, upgrading, or uninstalling; the installer does not forcibly terminate monitor operations.

**Upgrading from v5 or earlier:** run the renamed installer once. Those already-released updaters only recognize the old package names, so they cannot automatically download the renamed release. The installer keeps the existing installation registration and directory, replaces the old executable, updates shortcuts, and migrates an installed app's enabled startup command without overwriting a portable copy's startup entry. Existing settings remain in their original `%LOCALAPPDATA%\OdysseyInputSwitcher` directory; new users use `%LOCALAPPDATA%\ConnectedDisplayInputSelector`. No old-name compatibility executable or archive is shipped in new releases. For portable upgrades, extract the new executable and keep the existing settings directory. If replacing a portable copy in the same folder, its old startup entry remains recognizable; toggle Windows startup off and on in General to migrate it to the new executable.

The first ordinary launch opens the main form for setup. Setup does not enable Windows startup. Enable it later in Settings if desired; doing so does not hide the current window. Windows startup always launches directly in the tray, even if no saved configuration exists. Setup requests and startup failures are notified through the tray, without opening the main form or modal dialogs; double-click the tray icon to configure the app. Uninstall preserves input/monitor preferences and removes startup registration only when it points at the executable being uninstalled, not a portable copy elsewhere. Re-running Setup upgrades the same installation. In-app upgrades also work in this writable install location, but the Installed apps version reflects the last Setup run. Self-signed releases may still trigger Windows publisher and SmartScreen warnings.

The portable ZIPs remain available:

Open `dist\win-x64\ConnectedDisplayInputSelector.exe` on an Intel/AMD x64 PC, or `dist\win-arm64\ConnectedDisplayInputSelector.exe` on a Windows ARM64 PC. These are self-contained builds; an installed .NET runtime is not required. Keep the app executable after extracting any distribution archive. Single-file .NET deployment extracts native runtime files into the user's temporary directory. Self-signing does not establish a publicly trusted publisher; Windows warnings may remain.

The interface requires the **Microsoft Edge WebView2 Runtime**, which is included with Windows 11 and present on most Windows 10 systems. If it is missing, install the Evergreen Runtime from [Microsoft's WebView2 download page](https://developer.microsoft.com/microsoft-edge/webview2/), then restart the app. The installer and portable package do not install the runtime automatically; when it is unavailable the app reports the problem and falls back to the Windows interface.

1. Connect the PC to the monitor using HDMI or DisplayPort. Keep the monitor awake and the PC's connection active. If the monitor has a DDC/CI setting, enable it; its presence on this exact model is not assumed.
2. Select your monitor. When a new display type is first detected, the app recommends its best available model profile and asks whether to use it. Accepting saves the mapping for that type without switching inputs; declining leaves database browsing and custom settings available. The existing G93SD profile and saved monitor settings remain usable. Starting the app, refreshing, and selecting a monitor do not query or test its inputs. Save the selected monitor as your default under **General** if desired; no default is saved automatically. Windows startup remains tray-only, deferring recommendation prompts until you open the app.
3. Choose an input in the main window or tray. The optional pre-switch warning names the selected monitor and command; **Cancel** is the default. For inputs without a saved opt-out, the app reads the previous input before switching, then asks **Keep input?**. Confirm within **10 seconds**, or choose **Switch back**, to keep the new input or send one command restoring the previous input. **Don't confirm again for this input** saves an opt-out for that monitor and input only when you confirm. Have the physical Source control available: switching away can remove the DDC/CI connection and prevent automatic restoration.
4. Choose **Settings > Advanced** for **Model profiles**, **Manual inputs**, and **Diagnostics** within the same window. The native fallback exposes the same sections.

**Settings > Advanced** shows the app name, installed version, creator, process architecture, and source repository.

Display detection runs at startup, after display-topology changes, and when Windows resumes. Rapid changes are debounced; detection waits for any outstanding monitor operation before replacing its handles. Switching inputs does not itself trigger a scan. If a switch fails, use **Refresh displays** before trying again; the command may still have switched the monitor, so check the physical display first. Refreshing and selecting never query input values or send input commands.

The main window uses a blue-and-white design with a blue display-selection panel and rounded input cards in two columns; an unpaired final card spans the row. Settings, confirmations, and guided testing appear inside the same window. The window has a fixed border and uses per-monitor DPI scaling. Content scrolls when necessary.

The main window first opens centered within the primary display's working area. After you move it, its normal position is saved on finishing a move, hiding, or closing, and restored on subsequent launches and tray reopenings. Position is stored separately in `window-position.json` in the settings directory. Disconnected displays cause a fallback to the primary display center; partly off-screen windows are moved into the available working area after display or DPI changes. Tray startup does not show the window to restore its position.

The diagnostic log retains its own scrollbar, and confirmations default to cancellation.

## System tray

The app's monitor icon appears in the Windows notification area while running (possibly under the hidden-icons arrow). Its right-click menu contains the monitor heading, that monitor's visible configured input choices, and **Quit**. Tray input actions use the same selected monitor, saved input values, and confirmation as the main window; they are disabled when no valid monitor is selected or an operation is in progress.

Minimizing or closing the main window hides it without stopping the app; there is no separate **Run in tray** button. Double-click the tray icon to reopen it, then use the main window for Refresh and Settings. Choose **Quit** in the tray menu or **Settings > Advanced > Quit app** to stop the app; both wait for outstanding monitor operations or confirmations. This does not install a service.

**Settings > General > Run at Windows startup** is opt-in and applies only to the current Windows user. It registers the published executable's quoted path with `--tray` in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`; no administrator rights are required. At sign-in the app starts directly in the tray without opening its main window. Automatic update notifications remain in the tray until you choose **Settings > Advanced > Check for updates**. Uncheck the option to remove the registration. Keep the executable in a permanent location; after moving it, enable startup again from the new location. Windows Task Manager's Startup apps controls may independently disable launching. Development builds cannot enable this option. You can also launch a published executable with `--tray` manually.

## Updates

On launch, the app checks the [latest stable GitHub release](https://github.com/jeffstrasser/odyssey-input-switcher/releases/latest) and asks before downloading a newer version. **Not now** is the default. You can retry using **Settings > Advanced > Check for updates**. Tray-mode launches notify without opening the upgrade prompt. Drafts and prereleases are not offered; network errors and GitHub rate limits are reported without preventing monitor use.

While running, the app also checks every 24 hours, including in the tray. Daily checks run in the background and notify through the tray when an update is available; they never open the window, prompt for an upgrade, or disable monitor controls. Choose **Settings > Advanced > Check for updates** to review and install an available upgrade. Checks due during monitor operations, confirmation dialogs, or another update check are deferred until idle (the schedule is polled once per minute, including after sleep). Each accepted check attempt, including startup and manual checks, starts a new 24-hour interval; failed automatic checks are logged and shown in the app, with manual retry still available.

If you approve, the app downloads the ZIP for its running process architecture (x64 or ARM64), verifies the SHA-256 digest supplied by GitHub, and checks the executable's PE structure, architecture, and embedded version against the release. It stages only the application executable and closes before replacing it. A temporary copy of the old app performs the replacement and restarts the app. The backup is retained until the new app's core window and preferences have initialized and it reports readiness; WebView initialization can finish afterward. A failed launch, early crash, or missing readiness signal within two minutes restores the old executable; restart it manually after a failed update. Temporary installer files are removed by the initialized app without blocking its UI. Failed installs report their error; a retained `.update-backup` must be preserved or moved before retrying. Readiness is not a guarantee against later runtime failures.

In-place upgrades require the **published single-file release** in a writable directory. Protected installation folders, other running copies, or antivirus locks can prevent replacement; the app does not request elevation. Source builds cannot self-install. Saved input and monitor preferences remain unchanged. Release packages are self-signed; the digest verifies the downloaded archive against GitHub metadata, while self-signing does not establish public publisher trust. Old versions without this feature require one manual upgrade first.

New releases use whole-number versions: **2, 3, 4, ...**, with tags `v2`, `v3`, `v4`, and so on. Windows executable metadata uses the equivalent four-part version (for example, `2.0.0.0`); the app displays `2`. Release assets use `ConnectedDisplayInputSelector-win-x64.zip` / `ConnectedDisplayInputSelector-win-arm64.zip` names and GitHub SHA-256 digests. For local packaging, use `.\build.ps1 -Version 2`; the build otherwise defaults to the project version. Legacy dotted versions remain supported. Do not reuse version numbers. The in-app updater uses the native ZIP, not the universal Setup executable.

**Migration:** versions through 1.4.1 cannot parse whole-number release tags. Install version 2 manually using Setup or its native ZIP once; version 2 and later recognize subsequent whole-number releases.

## Settings and saved preferences

**General** contains startup, pre-switch warning, and default monitor preferences. **Advanced** contains **Model profiles**, **Manual inputs**, and **Diagnostics**. Startup and confirmation changes save immediately. Choose **Save monitor inputs** under **Manual inputs** to apply and persist all input edits together.

A small build-version footer at the bottom of every Settings tab shows the running application's version.

### Model profiles

The app first matches the EDID model ID from Windows against explicit input-source mappings from the [ddccontrol-db 20261026 release](https://github.com/ddccontrol/ddccontrol-db/releases/tag/20261026). If no exact mapping exists, it compares normalized model names or complete product identifiers within the matching manufacturer, including custom models. It does not guess a mapping from a generic display name, a manufacturer alone, or a partial product code. These community mappings are not verified on your display. The app downloads and verifies the same public archive for everyone, without sending your monitor model or identity, and caches it locally for offline use.

For a display type without an existing saved mapping, **New display type** names the detected monitor, recommended profile, and match reason. **Use recommended profile** saves the choice; **No, choose manually** declines it. Both decisions are remembered in `monitor-model-choices.json`, keyed by model ID or an identifiable normalized model name rather than a connection number. Another instance of an accepted type reuses its mapping without prompting. Hiding the app or changing connections during the prompt does not record a decision. Existing saved mappings and the already registered Samsung G93SD are retained without a new first-type prompt. No match leaves manual model selection or custom inputs available.

If the database has different mappings for the same model, **Settings > Advanced > Model profiles** starts with the exact match and lets you choose another. **Use selected profile** saves the choice without switching the display. Except for the G93SD default above, manually saved inputs take precedence unless you explicitly replace them. If the database is unavailable, you can retry the download; saved inputs and the built-in G93SD mapping still work.

To add an unrecognized connected monitor, select it, then choose **Settings > Advanced > Model profiles > Set up inputs manually...**. Add each input name and its known VCP value, check the review box, and select **Save monitor inputs**. The app saves the mapping locally for that monitor and reuses it when it reconnects. If Windows cannot uniquely identify the monitor, the mapping lasts only for the current connection.

Select a connected display in **Model profiles**, then choose **Browse by manufacturer and model...** at any time, including when a match was found automatically. Select the manufacturer, then the exact model printed on your display or in its documentation. The list includes models with usable input mappings; some manufacturers are listed by their three-letter EDID code. Applying a mapping does not query or switch the monitor. It is saved for that monitor when Windows can identify it uniquely; otherwise it applies to the current connection only. The G93SD returns to its built-in default when reselected.

To make a manually entered mapping reusable, choose **Manual inputs > Save as custom model...** after reviewing its inputs, and enter a manufacturer and model name. Custom models appear first when browsing and are available offline. This keeps a separate local copy and does not change the selected monitor's active inputs or transfer hardware test evidence.

### Settings backup

Choose **Settings > General > Export settings backup...** to save a ZIP of your saved monitor mappings, accepted/declined model choices, custom model library, preferences, window position, and legacy input settings, when present. The save dialog opens in Windows' **Documents** known folder, including its OneDrive location if Documents backup is enabled. You can choose another location. The export does not include diagnostic logs, validation journals, the downloaded database, or Windows startup registration.

To restore a backup manually, quit the app and extract the ZIP files into its settings directory, replacing the corresponding files. New installations use `%LOCALAPPDATA%\ConnectedDisplayInputSelector`; installations with legacy settings continue to use `%LOCALAPPDATA%\OdysseyInputSwitcher`. Per-monitor mappings reconnect when Windows reports the same monitor identity.

### Querying and testing inputs

In **Advanced > Manual inputs**, **Query and validate inputs...** combines monitor inquiry and guided testing. Inquiry retries transient read failures up to three times, reads capabilities and the current input, and merges numerically new candidates without replacing existing values, names, or visibility. It also offers a readable current input as an unverified candidate, even if it is absent from the advertised values; that reading does not enumerate every input. The screen separately lists advertised values and the current-input reading, including when either is unavailable; raw capabilities and failure details appear in Diagnostics. Unknown port types use **Input 1**, **Input 2**, and so on, never assumed HDMI/DisplayPort names. You can rename them later. Inquiry itself sends no writes. If no candidates are available, check the monitor's DDC/CI setting and connection or enter documented values; a connected display does not necessarily support DDC/CI.

A session includes every distinct valid input value in the editor, up to 32 commands, not an arbitrary value sweep. After acknowledging that you can recover using the monitor's physical Source control, **Start testing all inputs** begins the sequence. Each candidate gets a countdown, preflight communication checks, one write, a settling interval, bounded post-test reads, and a physical-observation prompt. The sequence waits for your answer before saving and moving to the next candidate. **Yes, input changed - save** saves the input immediately; **No change - remove** removes a confirmed nonworking command from the saved input list. **Not sure / skip** retains the candidate in the journal without enabling it for a newly configured monitor. Previously reviewed inputs survive an uncertain repeat. There is no automatic write retry or guaranteed restoration.

**Important:** a test can switch the monitor away from this PC and hide the app. Keep the monitor's physical Source control available. Inspect whether the selected physical input changed, return to this PC manually, then answer the prompt. A successful API call or matching readback alone remains **Inconclusive**. If the candidate was already selected before testing, start from another physical input and use **Retry this input** before confirming success or failure. No-change removal is available only with an accepted command, an intact readback, unchanged reported input, and your physical observation. Missing communication, lost responses, canceled tests, and disconnects do not imply failure and never remove settings.

Testing pauses when the display connection changes. Close the test window, reconnect, and choose **Resume input validation...** for the same uniquely identified monitor. Interrupted tests remain inconclusive, and confirmed results are preserved. Test intent and results are atomically journaled under `input-tests` in the settings directory before and after each step; inability to save intent prevents the write. A new session archives the prior journal. Results cannot be reused for a different monitor or changed input configuration.

The combined experience saves only physically confirmed new inputs. Removed failures and unconfirmed candidates remain in the test journal for recovery. **Finish** ends the experience, and **Stop / close** pauses it without rolling back already saved answers. Canceling before confirming results keeps existing switching inputs active and leaves queried candidates staged for review. You can also edit names or values in **Manual inputs**, check the review box, and choose **Save monitor inputs** without switching. Saved input evidence is separate from user configuration and provenance. Changing a tested command or observed name discards its old evidence. **Restore previous inputs** loads the backup from `profile-recovery` for review before another Save.

The Samsung G93SD mapping remains available through **Advanced > Model profiles**. There is no Development settings section.

Post-switch confirmation is separate from the optional **Ask before switching inputs** warning. Confirming with **Don't confirm again for this input** skips both prompts for that specific monitor/input and is included in settings backups. Other inputs and monitors still require confirmation. If the previous input cannot be read, the switch is blocked; there is no guessed restore value. Timeout, cancellation, hiding the window, and shutdown request restoration once, without retries. A failed restore is reported with instructions to use the physical Source control; Windows accepting a restore command does not prove that the display returned.

### Detailed communication logging

**Advanced > Diagnostics > Log detailed monitor communications** is off by default. Turning it on saves the preference and records subsequent Windows DDC/CI API calls: capability-length requests, capability replies, input reads, and input writes. Local JSON-line entries contain the monitor identity, UTC start time, elapsed milliseconds, request/value, reply, and native error code when a call fails. This is an API-level trace, not a raw I2C packet capture. It sends no additional commands and never treats accepted writes as verified physical switches.

The screen indicates whether logging is on, off, or stopped by an error and shows its location. **Open communication log folder** lets you inspect `%LOCALAPPDATA%\ConnectedDisplayInputSelector\diagnostics\monitor-communications.jsonl` and its `.previous` rotation. Each file is bounded to 2 MB; oversized replies are explicitly marked as truncated. Turning logging off stops further records, including results arriving from an outstanding call, but retains existing files. Logging failures stop detailed logging and appear in the app's error panel without changing monitor results. Check disk space/permissions, then toggle off and on to retry. Logs stay on this PC; review monitor identities and replies before sharing them.

**Settings > Advanced > Manual inputs** supports any number of input sources. Choose **Add input** or a row's **Remove** action to edit the list (the native fallback uses a blank table row and **Delete**). Each row has a name (1-48 characters without control characters), a VCP `0x60` value (decimal or `0x` hexadecimal, 0-65535), and **Show**. Blank values disable switching. Buttons, tray actions, and confirmations use the saved names. Changes do not send monitor commands.

Profiles are saved in `monitor-profiles.json` in the settings directory, keyed by a unique Windows monitor-interface identity. Advertised values are remembered as **Advertised**, not a validated configuration. Explicitly reviewed settings are saved as **UserConfigured**; neither provenance implies hardware verification. Profiles from earlier releases have **Unknown** provenance and keep their existing values for a one-time review rather than silently trusting potentially incorrect discovered mappings. Each monitor keeps its own inputs, names, values, visibility, and provenance even while disconnected or when the app restarts. Reconnecting an identifiable monitor reuses its saved settings without rediscovery. A new monitor never inherits another monitor's mapping. If Windows cannot provide an unambiguous identity, configuration lasts only for the current connection and must be entered again after rediscovery.

Hidden inputs disappear from the main window and tray, and the remaining cards reflow without empty slots. If no inputs are configured or all are hidden, the app directs you to **Settings > Advanced > Manual inputs**.

Display names use the active Windows display-configuration/EDID target matched to the physical monitor's GDI display and interface, falling back to the Windows device description or physical-monitor description when necessary. A generic physical description such as **Generic PnP Monitor** does not override an available model name. Model names and EDID manufacturer/product codes are never used as profile keys. Conflicting, mirrored, or multi-physical-monitor mappings are not guessed. When no model name is available, the app says **Unidentified monitor** and explains the limitation.

**Settings > Advanced > Diagnostics** contains the detailed log, process architecture, selected display, physical description, Windows device and display-target names, chosen name source, EDID metadata flags, interface matching, input provenance, and saved default. **Read monitor diagnostics** reads VCP `0x60` and the raw capabilities string; each read's error is shown independently. A current value or `60(...)` capabilities list does not prove a working write mapping. Initial setup uses model profiles without reading capabilities, querying the current input, or writing commands. For a read-only developer inquiry of connected hardware, run `dotnet run --project tests\SwitcherTests.csproj -- --monitor-inquiry`; ordinary tests remain hardware-free.

Errors use plain-language guidance in the app, with technical details retained in Diagnostics. The latest error remains visible until dismissed, even if it happened while the window was hidden or a refresh cleared the normal status. **Details...** opens Diagnostics. Errors do not produce Windows notifications; update-available and still-running informational notifications remain enabled.

**Migration:** old `inputs.json`, `input-names.json`, and `input-visibility.json` files are preserved. When present, **Use previous settings** imports their resolved values, names, and visibility for the selected monitor only; choose **Save monitor inputs** to keep them. The Samsung G93SD model profile retains DisplayPort `0x0F`, HDMI `0x05`, and Micro HDMI `0x06`; do not use this model mapping for an unrelated monitor. Importing settings sends no commands.

DDC/CI support does not guarantee input-source switching. Capabilities may be missing, malformed, or inaccurate, even on a correctly identified monitor. All advertised inputs retain neutral numeric names until reviewed; standard MCCS names are not assumed to describe the physical ports. The G93SD was observed to report a generic physical description, a Windows/EDID name of **Odyssey G93SD**, and capability model **FALCON** with conventional input values that differ from the owner's confirmed `0x05`/`0x06` HDMI mapping. Its exact `SAM773D` identity receives the built-in mapping automatically; unrelated monitors do not. Correct other values and names manually, then review and save. Do not brute-force values. Use **Ask before switching inputs** in **General** to reenable confirmations.

The default monitor, input-confirmation and detailed-logging preferences are stored in `preferences.json` in the settings directory. Defaults match a unique Windows monitor-interface identity, **not the first list position**, display number, or generic description. If the saved default disappears while multiple monitors remain, none is selected automatically. **Clear default monitor** in **General** removes the monitor preference; the same section shows the selected monitor and saved default. Changing ports/drivers may change Windows' interface identity and require saving the default again. Mirrored displays or drivers that do not expose an unambiguous physical-monitor identity cannot be saved as defaults; select those manually. A sole connected monitor is still selected automatically, even if a different default was saved.

The app does not write on startup, automatically switch after discovery, brute-force input values, change brightness/power, or control all displays.

## Limitations and recovery

`SetVCPFeature` returning true means **Windows accepted the command**, not that the physical monitor changed input. The app deliberately does not claim switch verification or perform a readback after switching. A failed command can also mean that the monitor switched and dropped the control connection before Windows received a response. Check the physical monitor; do not blindly retry.

The originating PC may no longer be able to control the monitor once another input becomes active. This is not a network or USB remote: switching back may require the physical Source control, or an app on the other connected PC if that active path supports DDC/CI. Docks, adapters, KVMs, drivers, inactive cables, sleep states, HDR/firmware behavior, and incomplete monitor MCCS support can affect communication. A USB cable by itself is not this app's control path.

Windows monitor configuration calls can take seconds and do not expose a reliable cancellation API. They run off the UI thread; other monitor actions are disabled while a call is outstanding. Exit and automatic refresh wait for the call to finish so physical monitor handles are not destroyed underneath it. No input commands are sent as part of local build validation.

## Build from source

Install the **.NET 10 SDK** for your Windows development PC from [Microsoft](https://dotnet.microsoft.com/download/dotnet/10.0). Visual Studio and C++ build tools are not required. Internet access is needed for the runtime packs on the first self-contained publish.

Install [Inno Setup 6.7.3](https://github.com/jrsoftware/issrc/releases/tag/is-6_7_3) to build the installer (`winget install --id JRSoftware.InnoSetup --exact --version 6.7.3`) and install the WebView2 Runtime for the UI smoke tests. Then run `.\build.ps1` in PowerShell (subject to your organization's script execution policy). It generates the icon, runs hardware-free tests and WebView2 smoke tests, publishes and verifies both native ZIPs, compiles one universal Setup executable, and writes `dist\SHA256SUMS-VERSION.txt`. Inno Setup is only a build dependency; users need neither it nor an installed .NET runtime.

Use `-InnoCompiler 'C:\path\ISCC.exe'` for a nonstandard compiler location. Use `-SkipInstaller` for portable-only builds, or `-Architecture win-x64 -SkipInstaller` / `-Architecture win-arm64 -SkipInstaller` for one native ZIP. Setup requires both architectures, so a partial build without `-SkipInstaller` fails rather than using stale payloads. The installer source is `installer\ConnectedDisplayInputSelector.iss`.

### Release automation

Open [Actions > Build and release](https://github.com/jeffstrasser/odyssey-input-switcher/actions/workflows/release.yml), choose **Run workflow**, select **main**, and run it. Each manual branch run reads the latest default-branch project version and increments its major number: the first run after 1.4.1 releases **2**, then **3**, and so on. Do not pre-increment the project version.

The workflow installs the pinned compiler with a verified SHA-256 digest, builds and verifies all packages, and smoke-tests install/reinstall/uninstall on native x64 and ARM64 GitHub-hosted runners. After all checks pass, it verifies artifact checksums, commits the new project version to the default branch, atomically pushes that commit and its matching tag, and publishes a GitHub release with generated notes. Assets are the universal Setup executable, both portable ZIPs, and the checksum file. Builds use the resolved source revision throughout. Release runs are serialized; a conflicting branch update, existing tag, or branch protection that disallows the workflow's push fails explicitly rather than overwriting work. The repository must allow the workflow token to write contents and push to the default branch.

Pull requests still build and test unsigned, without signing secrets, changing versions, or publishing. Matching `v*` tag pushes also build, test, and publish, without incrementing again (legacy dotted tags remain supported). Manual runs on non-default branches are rejected. If publication fails after the version/tag push, fix the failure and run `gh workflow run release.yml --repo jeffstrasser/odyssey-input-switcher --ref v2` (substitute the existing tag) to retry without consuming another version. A fresh manual run on main starts a new release.

### Self-signed release signing

Release runs require the repository Actions secrets **SIGNING_PFX_BASE64** (base64-encoded, password-protected PFX containing the private key) and **SIGNING_PFX_PASSWORD**. Configure them in the repository's **Settings > Secrets and variables > Actions** before starting a release. Missing credentials, invalid/expired certificates, signing failures, missing timestamps, or signature verification failures stop publication; there is no unsigned release fallback.

Use one protected code-signing certificate across releases, rather than generating a new publisher key for each build. For example, create a certificate in your current user's personal certificate store:

```powershell
$certificate = New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=Connected Display Input Selector' -CertStoreLocation 'Cert:\CurrentUser\My' -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyExportPolicy Exportable -NotAfter (Get-Date).AddYears(3)
.\build.ps1 -SigningMode SelfSigned -SigningCertificateThumbprint $certificate.Thumbprint
```

For CI, export that certificate as a password-protected PFX to a secured location outside the repository, then configure the two secrets above. Never commit a PFX, private key, password, or base64 private-key data. CI loads the PFX key in memory; it does not install a trusted root certificate. Keep the key backed up securely and rotate it deliberately before expiry.

The build signs both native app executables using SHA-256 **before** creating ZIPs. Inno Setup uses the same signer for Setup, its temporary copies, and the embedded uninstaller. Signing requires a timestamp (default `http://timestamp.digicert.com`, configurable with `-TimestampServer`); checksums are generated from the final signed artifacts. Native Authenticode verification rejects tampered files and certificate errors, allowing only the expected untrusted self-signed root. The updater still verifies final release digests and executable architecture/version.

**Trust limitation:** a self-signed certificate is not trusted by default on recipients' computers. Signing and timestamping do not create SmartScreen reputation, remove warnings, or establish public publisher trust. The app and installer never add the certificate to Windows Trusted Root stores. Do not advise users to bypass warnings or install a root certificate merely to suppress them. Publicly trusted signing would require a separately chosen certificate or signing service and still would not guarantee warning-free downloads.

Local builds remain unsigned unless `-SigningMode SelfSigned` is explicitly supplied. To check signing without a production key, run `.\tests\SigningSmoke.ps1 -Executable .\dist\win-x64\ConnectedDisplayInputSelector.exe` after building. It creates and removes a short-lived test certificate in the personal store, signs only temporary copies, and checks PFX loading, tamper rejection, and missing timestamp/credential failures. It never installs Windows trust or launches monitor operations.

For local installer validation, run `.\tests\InstallerSmoke.ps1 -Installer dist\ConnectedDisplayInputSelector-Setup-VERSION.exe` after a full build. This installs and uninstalls in a temporary directory and checks native payload bytes, shortcut targets, Installed apps branding, and migration from an old executable and installed startup command. The Start menu page is disabled, so Inno Setup ignores `/GROUP`; the test checks the actual default folder. Run on a disposable Windows test account with no existing app installer registration; it makes temporary Installed apps, Start menu, and startup-registry fixtures, restoring prior values afterward. It does not launch the monitor app.

If script execution is disabled, run these equivalent commands directly, replacing `dotnet` with `.\.tools\dotnet\dotnet.exe` if using the folder-local SDK:

```powershell
dotnet run --project tools\IconGenerator.csproj -c Release -- assets\monitor.ico
dotnet run --project tests\SwitcherTests.csproj -c Release
dotnet publish ConnectedDisplayInputSelector.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false -o dist\win-x64
dotnet publish ConnectedDisplayInputSelector.csproj -c Release -r win-arm64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=false -o dist\win-arm64
```

Those direct commands publish executables only. Use the full build script to produce release ZIPs, checksums, and Setup.

Cross-publishing ARM64 on an x64 PC is supported; it does not prove ARM64 execution. The hardware-free tests cover value parsing, saved-value overrides and preset restoration, sole-monitor selection, missing/duplicate/reordered default identities, monitor and confirmation preference serialization, single-write/no-readback behavior, write failures without retries, native interop structure sizes, and exactly-once release of valid zero-valued physical-monitor handles. Physical switching and native ARM64 execution need the corresponding hardware.

Input-name tests cover validation, persistence/restart, restoring defaults, literal ampersands, stable VCP mappings, and long-label/editor/confirmation layout at 10, 16, and 24pt fonts. Layout checks cover compact default window dimensions, button rendering and descriptions, and every settings tab fitting without scrolling. Repeat the suite with `dotnet run --project tests\SwitcherTests.csproj -c Release -- --dpi-unaware` to also exercise 100% logical scaling independently of the desktop's DPI setting. Add `--layout-only` to run the UI/preference checks without the package and installer tests. UI painting failures fail the runner rather than opening a JIT error dialog.

Visibility tests exercise all eight show/hide combinations at those font sizes, including main/tray parity, gap-free reflow, all-hidden guidance, restoring hidden inputs, persistence/restart, and preservation of custom names and VCP values.

Daily-update tests use a simulated clock and fake HTTP responses to cover the exact 24-hour deadline, sleep/resume, busy/confirmation deferral, overlapping checks, nonblocking monitor operations, failure reporting, and shutdown cancellation. Run them independently with `dotnet run --project tests\SwitcherTests.csproj -c Release -- --daily-updates-only` (add `--dpi-unaware` for 100% logical scaling); no network requests or system-clock changes are made by these tests.

Update tests cover version comparison, architecture-specific release selection, invalid metadata, digest mismatch, cancellation, safe ZIP extraction, executable structure/version/architecture validation, locks, readiness signals, and rollback after failed launches or early crashes. Startup tests cover quoted executable paths, invalid paths, development-build rejection before registry writes, hidden initial visibility with a tray icon, and reopening the main window. They do not enable Windows startup or simulate sign-in. After running the Release tests and publishing x64, `.\tests\UpdateSmoke.ps1 -PublishedExecutable .\dist\win-x64\ConnectedDisplayInputSelector.exe` exercises the real published installer with a harmless test executable, including initialization readiness, restart, and staging cleanup. Run that smoke test on x64 Windows; it never starts the monitor UI or invokes monitor APIs.

The working mapping is confirmed by the owner's testing of the supplied app, not by sending commands during development. Local x64 UI validation does not prove native ARM64 execution or physical switching with this revised build.

## Sources

- [Samsung canonical exact-model product page](https://www.samsung.com/us/business/monitors/gaming/49-odyssey-oled-g9-g93sd-dual-qhd-240hz-0-03ms-g-sync-compatible-curved-gaming-monitor-with-glare-free-sku-ls49dg934snxgo/)
- [Samsung exact-model support and manual downloads](https://www.samsung.com/latin_en/support/model/LS49DG934SNXGO/) (English manual listed as `BN81-26440B-02_WUG_G95NC G93SC G93SD G91SD_NA LATIN_ENG_250509.0.pdf`)
- [Microsoft: low-level monitor configuration](https://learn.microsoft.com/en-us/windows/win32/monitor/using-the-low-level-monitor-configuration-functions)
- [Microsoft: physical monitor enumeration and handle ownership](https://learn.microsoft.com/en-us/windows/win32/api/physicalmonitorenumerationapi/nf-physicalmonitorenumerationapi-getphysicalmonitorsfromhmonitor)
- [Microsoft: Windows monitor-interface identities](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-enumdisplaydevicesw)
- [Microsoft: SetVCPFeature, including MCCS compatibility warning](https://learn.microsoft.com/en-us/windows/win32/api/lowlevelmonitorconfigurationapi/nf-lowlevelmonitorconfigurationapi-setvcpfeature)
