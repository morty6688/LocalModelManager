# Local Model Manager

[中文](README.md)

A Windows WPF launcher for local llama.cpp inference and the MCP tools used by its chat page.

## Quick start

Download the Windows x64 ZIP from [Releases](https://github.com/morty6688/LocalModelManager/releases), extract it to a writable folder and run LocalModelManager.exe. Install .NET Framework 4.8, WebView2 Runtime and Python 3.12 or newer on PATH. Install the engine and CUDA libraries under Runtime, then download or select a GGUF under Model Management. Some MCP servers require Node.js.

The archive includes a clean deployment folder. Models, the inference engine and personal data are excluded. Preserve your existing deployment folder when upgrading. A command-line path or Qwen.path takes precedence. Run .\package.ps1 to build the archive.

## Preset management, tuning and maintenance

- Launcher, Preset Management and Model Benchmark share powers of two from 4K to 1M, limited by model support, plus the model maximum and current custom value. Launcher and Preset Management still accept manual input.
- Preset Management → Smart Recommendations defaults to Balanced. Speed prioritizes decode throughput, Long Context favors the largest tested window, and Low Resource minimizes combined VRAM and RAM peaks. Balanced weights throughput, first-token latency, logarithmic context size and memory use at 40%, 20%, 20% and 20%. Switching goals only previews settings.
- The last ten benchmark results are filtered by model, adapter, GPU and engine. Historical ranking is independent of current load. Suggestions rank green results first, then amber, using the selected goal within each tier. If all results are red, results remain visible for reference while the app tries a resource estimate. With one usable sample, goals may coincide. Legacy base results are fallback references with unverified hardware and engine. Test multiple windows and settings. Short prompts do not measure long-input performance.
- Without suitable benchmarks, estimates use GGUF metadata, hardware headroom and historical peaks. Speed caps context at 8K, Balanced uses the scene target or 32K as a reference, Long Context explores the supported limit and Low Resource favors Q4 KV with at most 4K. Gaming mode keeps inference on CPU.
- Threads, batch and microbatch sizes, GPU layers, Flash Attention and KV precision can be saved in a preset. Applying the editor to the launcher stores them per base model for the next start. GPU 0 uses CPU, 999 requests full offload. Manual layers disable auto-fit. Disabling Flash Attention selects f16. Restore defaults to use launch.cmd. Non-default arguments have separate history and prompt caches.
- Model Benchmark separates hardware performance (speed and resource recommendations) from model capability. For capability, stop the chat service, choose one context size and select any subset of tasks. Each request is independent with up to 8,192 generated tokens. Use 64K or more for the full suite.
  - Advanced (default) tests code tracing, constrained optimization, SQL, routing and three increasingly long log tasks. Each task awards two points per correct field, five fields per task, 70 points total. Basic keeps the original seven tasks. Click a task name to grade the first three against their rubrics. The last four are automatic. Generated code is never executed.
  - Choose two runs within a suite to review answers, scores and elapsed times. The difference uses only tasks graded in both runs. Skipped, incomplete and pending tasks are excluded. Final answers and scores are stored under `benchmarks/ability-v1` in the configuration directory. Match contexts, inference settings and engine builds where possible. This small suite is for local comparison and scores can vary across samples.
- Open Model Benchmark in the sidebar. Model and edition independently follow the test configuration by default. Override the edition with the base version, compatible Heretic version or a local LoRA. Changing the base model resets a manual adapter choice to follow the configuration. Choosing a different local base model keeps the inference parameters, caps the window, skips the original LoRA and shows that model’s history. You can select a built-in preset, a saved preset or an unsaved editor draft without applying it. Stop the chat service and check one to four context sizes across the common and More options groups (collapsed selections still run). Tests run in ascending order. The configured window is selected by default. Switching models keeps compatible manual selections. Each run starts a fresh local server without MCP or disk prompt caching. A short fixed prompt generates 64 tokens. Results include load time, latency to first nonempty output, engine decode speed, sampled peak VRAM and peak working set. The window is not filled. Runs can be cancelled. The last ten results per model are retained. Settings and results live under tuning and benchmarks in the configuration folder.
- Enable automatic model shutdown on game launch in Settings. While the manager is running (including in the tray), it checks selected game processes every five seconds. Local Steam libraries are scanned every minute or on refresh. Game paths are queried only with limited process access. Unavailable paths are skipped until the next poll. Exact paths are merged with Windows entries and exclusions are preserved. Games missing local Steam launch metadata or a supported executable can be added manually. Checking or unchecking an entry saves it and moves it between Enabled and Disabled. Switching tabs keeps the search query. Browse to add one or more executables by exact path, or enter semicolon-separated names to match any process with those names. Manual entries can be removed. Detection interrupts generation and stops the local API once per game process. Optionally enable automatic resume after games exit (off by default). Once all selected games have exited, the manager restores only a model it stopped for gaming in this session, using its previous launch arguments and the currently saved MCP configuration. Manual stops and idle unloads never trigger a resume. Starting a model, disabling either option or exiting the manager cancels the pending resume.
- In Settings, expand the disk prompt cache details to inspect size and recent use or writes, remove a group or confirm cleanup of stale groups. Model deletion optionally removes associated caches. The global cap defaults to 0 (unlimited). A positive cap triggers oldest-first cleanup each minute. Active and unidentified groups are protected, so actual usage may exceed the cap. Legacy timestamps initially reflect the last write.
- Performance shows the latest embedded chat request with total time, first output, prompt and generation timings, estimated streaming reasoning and answer durations, token reuse and context consumption. Each API call is separate. Timings overlap and missing fields are unavailable. Only the latest numeric summary is retained in memory for this server.
- Resource protection checks headroom before launch and warns after three consecutive five-second samples reaching a configurable threshold (95% RAM, 98% VRAM or 2,048 pages/s read and written). Optional idle restart halves the context down to 4K or reduces explicitly set GPU layers when only VRAM is constrained and over 4 GiB of RAM is free. It attempts one adjustment per launch and tries to roll back on failure. Saved launch settings are preserved. Restarting disconnects local API clients.
- Idle unloading is off by default. The running manager polls counters and queues every five seconds. Work, queued requests or missing metrics reset the timer. It checks again before stopping the service. Tray mode works. External clients must reconnect after a manual start.
- Stable GitHub releases are checked daily by default. Weekly and manual checks are available. Automatic installation is opt-in. Manual and automatic downloads are verified against the release SHA-256 digest. A full exit replaces application files and keeps Qwen.path, configuration and models. The previous binaries are backed up in .previous. Python 3.12+ and write access to the app folder are required. Hiding to the tray does not install updates.

## Usage

Reopening the app brings the existing window forward. Use the sidebar to switch between the dashboard, performance monitor, model management, MCP management, runtime and settings. 模型管理 opens on 本地模型 (Local models) and remembers the last selected tab during the session. Search results persist while navigating. Settings are saved automatically. Model downloads can continue in the background. Selecting a local model returns to the dashboard. Wait for service changes, runtime installation and file migration to finish before navigating.

1. Run `bin\Test\LocalModelManager.exe`. Pick a GGUF from the local list or browse for an external file. Split files are grouped and checked before startup.
2. Select the base model or Heretic v3. The latter requires the matching Qwen4-35B-A3B UD-IQ3_XXS weights and LoRA.
3. Context choices follow the architecture-specific context_length in the first GGUF shard. Type integers, K or M (32K = 32768, 1M = 1048576). The minimum is 512. Known limits are enforced. Unknown models offer presets through 32K and manual entry through 1M. Model, edition and valid context settings save automatically to manager.json. Context lengths are remembered per model path and shared by its LoRAs. Invalid input leaves the saved value intact. Hardware can limit usable context.
4. MCP selections on the launcher, including the four-tool preset and Clear, save to mcp.json immediately without starting a model. Changes take effect on the next service start or restart. Changing settings does not interrupt inference. Performance monitoring continues to show the running model. Restart interrupts generation. Open the chat or refresh its page when ready. Stop unloads the model. Closing the manager leaves the service running.
5. Copy the API base URL `http://127.0.0.1:18080/v1` for other clients. Configure their tools separately.

## Startup and system tray

Settings → 启动与托盘 controls launch at Windows sign-in, automatic model startup with the saved LoRA, context and MCP selection, starting hidden, minimizing to the tray and closing to the tray. Only the tray icon is on by default. Sign-in startup registers the current executable for the current user. Automatic model startup reuses an existing service and skips a missing saved model instead of selecting another.

Click the icon or reopen the application to restore the window. Right-click to open chat, monitor performance, start or stop the model, or quit the manager. Stop the model first to release its resources. Quitting the manager leaves inference running.

## Disk prompt cache

Enabled by default in Settings. Changes take effect on the next manager launch of llama-server, which must support --cache-disk. The limit defaults to 4 GiB per group (1–64 GiB). Changes to the model, LoRA, engine file or context size can create a separate group with its own limit. Settings live in config\disk-cache.json. The shared data\prompt-cache directory migrates with the data.

Stopping or restarting through the manager allows up to 30 seconds for a graceful shutdown and cache write. A forced exit may lose recent entries. The engine considers prompts of at least 1,024 tokens. Reuse depends on matching prefixes and model state. Loading weights still takes time. Cache files may contain sensitive conversations. Disabling caching retains existing files. To clear them, stop the service and remove the files in that directory. The experimental format may change between versions.

## MCP management

Open MCP 管理 in the sidebar. Search MCP Registry for local stdio packages, search npm directly or look up an exact PyPI name. Check the package, publisher, version and permissions before installing. On the launcher, select individual tools or use 全选 (select all), 默认四项 (default four), or 清空 (clear all). Changes save automatically and take effect on the next service start. Installation alone never restarts the service. A registry listing is not a security review. Install only trusted packages.

MarkItDown registers its conversion tool before loading ONNX Runtime and other converters to avoid discovery timeouts. The first conversion may take several extra seconds.

The installer uses local Node.js / npm with lifecycle scripts disabled or Python / uv (pip fallback) with wheels only. PyPI defaults to its official index. Choose package mirrors in Settings. Remote-only servers, packages requiring builds and ambiguous entry points are unsupported. Check stdio support for direct package results. If arguments or credentials are needed, edit the entry's args or env in mcp\available.json under the configuration directory and reopen the manager before enabling. Packages go to mcp\servers under the shared folder, or data\mcp-servers if the original MCP folder was left behind.

### Installed MCP management

Open MCP 管理 → 已安装 → 推荐安装 for task-based suggestions. Already installed tools are marked and cannot be installed twice. Select several tools and click 安装所选 (Install selected) to review and confirm once. Tools install in selection order. Failed items stay selected with a reason for retry. Review the package name, registry and version before confirming. Downloads follow your source preferences. Enable new tools separately in the launcher.

MCP 管理 opens on the leftmost 已安装 (Installed) tab by default, showing installed versions and saved selections. Settings → MCP 更新策略 controls MCP checks independently of runtime updates. Opening Installed checks once per local calendar day by default. Weekly reuses results for seven days. Manual reads only local data. Results persist across restarts. Check for updates always forces a fresh query. Use 全部更新 (Update all) to review the proposed versions and confirm. Updates run sequentially. A failed download leaves the previous version in place and the batch continues. Hover over failed rows for details and retry remaining updates. Refresh reads the local catalog. Check for updates compares npm, PyPI and GitHub releases without installing them. Local scripts such as Web Search are maintained manually. Stop the model before changing an active tool. Updates and uninstalls require confirmation.

Updates verify a separate installation before switching the configuration, preserving arguments, environment variables and the read-only Filesystem / Git adapters. Uninstall removes the registration and dedicated installation directory. Shared npm dependencies, local scripts, download caches and separately stored memory data remain. Back up personal files in a dedicated installation directory before uninstalling.

## Performance dashboard

The launcher shows theoretical estimates alongside a projection from measured usage. Every 10 seconds while ready, it tracks the sample with the highest combined engine working set and dedicated VRAM for each model, adapter, context, engine and GPU. The projection adds current background usage. Hover for the timestamp. A measured peak does not imply a full context. Shared data/resource-history stores readings without conversation content.

While visible, the launcher refreshes every 3 seconds. It shares calibration and risk rules with recommendations. Matching service measurements take priority, followed by the matching benchmark with the largest combined VRAM and RAM peaks, then the theoretical estimate. Legacy scores without device fingerprints do not calibrate resources. Recommendations show projected headroom at evaluation time. It counts a VRAM shortfall against available RAM. A resulting RAM deficit over 1 GiB is red. Otherwise, less than 1 GiB of VRAM or 2 GiB of adjusted RAM remaining is amber. Green indicates sufficient headroom with complete data. Warnings never block startup.

Settings → 性能监控 independently controls page file usage, committed memory and paging rates. All three are visible by default. Page file usage refreshes every five seconds. Page input/output rates include mapped files. 拆出聊天 moves the current chat into a separate window and opens the dashboard. With enough space on the current display, the manager uses Windows Snap (Win+Left, Win+Right) for monitoring and chat. Shortcuts are sent only to the foreground target with no modifiers held. If snapping is unavailable, the visible frames tile side by side. Use 放回主窗口 or close the chat window to dock it again.

Hover over either memory card for color swatches matching the bar, amounts and percentages. Purple marks the llama-server dedicated VRAM or physical working set. Green or blue shows other usage, slate marks driver reservations and light gray shows available capacity. If Windows cannot identify the GPU or read process counters, the bar shows overall usage only.

性能监控 samples Windows physical memory, the first NVIDIA GPU's total usage, VRAM and temperature, and the llama-server working set once per second while visible. The manager enables --metrics for local launches. Restart older running services once. The dashboard reads only the local loopback /metrics and /slots endpoints.

Live TPS estimates output token deltas for the same request. While idle the card shows the mean for completions in the latest observed interval, falling back to the service average. The chart covers 60 seconds with zero for idle samples. Prompt and generation averages use separate token and processing time totals since service startup. Device-wide VRAM and process working set are distinct measurements.

## Local models

Open 模型管理 → 本地模型 to inspect GGUF weights, adapters, partial transfers and failed downloads in registered download folders. Shards appear as a group. Totals sum the sizes of the listed files, including auxiliary and temporary files, excluding the runtime and external directories. A complete shard set does not imply tested inference. Search, sort, open the folder or select a model, then start or restart from the main window.

The confirmation shows all target files and their combined size. Deletion is permanent and bypasses the Recycle Bin. LoRA adapters are managed separately. Stop or switch the active model before deleting its files. Pause downloads and refresh before deleting.

## Download source priorities

Preferences in 设置 → 下载源优先级 are saved automatically. They travel with config\download-sources.json without changing global package managers or system proxies. Main models prefer ModelScope and LoRA prefers Hugging Face by default. Choose each independently and optionally bind ModelScope to a physical adapter. If fallback is enabled, a failed or empty lookup tries the other service. Transfers switch only when repository, filenames, shard sizes and all SHA-256 hashes agree.

Choose MCP Registry, npm or exact PyPI lookup. Prefix searches with registry:, npm: or pypi: to override once. Install and upgrade npm packages via the official index or npmmirror, and Python packages via PyPI, USTC or TUNA. Mirror failures fall back to official indexes when enabled. The engine, CUDA and GitHub MCP can download via GitHub Releases or the official API. Release metadata and checksums still come from official sources. Fallback is enabled by default.

## Model downloads

In the 下载目录 (Download folder) card under 设置 (Settings), use 浏览 to select a dedicated download folder with the modern Windows folder picker, including its address bar, search and navigation pane, or enter an absolute local path. A folder selection applies immediately. Press Enter or leave the field to apply a typed path, or press Esc to revert. Models, LoRAs, runtime downloads and MCP caches share this setting across restarts. With no setting, a blank path or 恢复默认, the app follows the Windows Downloads known folder, including redirected locations. In the shared layout, stop the service before changing paths. Changing folders moves config and data. Models and installed components stay in place unless selected. To move them, stop the service and downloads, check 同时迁移已有文件 before choosing a new folder. This option resets after the move. This includes models, LoRAs, partial downloads, runtime archives, MCP caches and junction-linked MCP installs in the current categorized folders. Nested folders and name conflicts stop the move. Cross-volume copies are SHA-256 verified before removing originals. Download status reflects the current folder. The library includes the default and previous folders (models, lora and legacy hub and adapters folders, skipping loose files at the Windows Downloads root). 打开配置目录 in the download folder card opens config in the shared root, including manager.json, mcp.json and its backup, presets, launch arguments, download-folders.json and download preferences. Memory is under data. Engine and CUDA archives and partial downloads use runtime/llama.cpp and runtime/cuda. Manager-launched MCP processes use mcp/cache for npm, uv, pip and Playwright. Migrated MCP installations keep their original launch paths. Verified archives from previous locations can be reused. Installed binaries and rollback backups live in runtime/engine and move during full migration.

Open 模型管理 → 模型下载. Paste a public ModelScope or Hugging Face repository URL, enter `owner/repository`, or search the preferred source by keyword. Click 查看版本, filter quantizations and select a row to download. ModelScope is the default. Direct mode binds to a physical interface and uses Alibaba public DNS for ModelScope hosts without changing Windows settings. Default networking follows system routing and TUN.

- Public GGUF weights with SHA-256 metadata are grouped by shard set. Verified files appear under the selected folder in `models/owner/repository`. The running model stays unchanged.
- One job at a time. Switching pages keeps the download running and shows progress in the sidebar. Pause to resume later. After reopening the manager, list the versions again to find the last selection. Closing the main window during a download requests a pause first.
- Requires Python 3.13 or later on PATH. Only the standard library is used. The build copies the worker script beside the executable. Use trusted repositories. SHA-256 checks the content against the repository manifest.

## LoRA adapters

After listing versions, open the community model card in your browser to see the publisher’s description on ModelScope or Hugging Face. The quantization column shows hints inferred from GGUF file names. These do not measure quality or hardware compatibility.

In Model downloads, select LoRA adapters, enter a Hugging Face repository and list versions. Download a GGUF LoRA matching the base model and select it under Version / LoRA in the main window. Select Original to disable it. Downloads support resume and SHA-256 verification. Format checks cannot guarantee base model compatibility. Direct safetensors loading is unsupported.

## Runtime

Settings → Runtime update policy defaults to Weekly. Runtime checks on first visit, reuses successful results for seven days, then refreshes on the next visit. Latest build checks once per local calendar day. Both include prereleases. Stable only requests the latest official non-prerelease once per local calendar day. Manual only inspects local versions until you click Check for updates. This button bypasses the timer in all modes and respects Stable only. Checking does not download packages or restart the service. Select an official Windows x64 llama.cpp build and matching CUDA runtime, then choose Install / Update. Keep at least 4 GiB free. The installer verifies the archives and tests the version and CUDA device in staging before switching the local bin directory. Restarting a running service requires confirmation. Roll back to restore the previous environment. The installer leaves NVIDIA drivers and the system CUDA Toolkit unchanged.

## Build

Use the Windows .NET Framework 4.8 compiler and WPF.

```powershell
.\build.ps1 -QwenPath 'D:\your-folder\Qwen4'
.\bin\Test\LocalModelManager.exe
```

Pass `-Build Release` for a separate release build. Specify the deployment directory via the first argument or Qwen.path beside the executable. Keep the launchers and config, data, engine and mcp directory junctions in the deployment directory. Legacy standalone deployments without junctions remain supported.

## Configuration and recovery

- The running model takes precedence. Successful launches persist settings in manager.json. Legacy launchers keep their fixed defaults.
- The manager backs up mcp.json to mcp.json.bak when the selected MCP set changes. Restarting with the same selection preserves the backup. A separate hidden process sends Ctrl+C to the server so that shutdown cannot interrupt the UI. The manager verifies health, model path, context and selected tools, and attempts to restore the previous configuration and service on failure.
- The server binds to 127.0.0.1 on port 18080. Use only trusted configurations and models. MCP processes run with your permissions. GitHub requires authentication.

### Scene switching, estimates and logs

- Selecting a launcher preset applies it immediately. In Preset Management, New Preset starts with the launcher configuration. Edit the name, model, adapter, context, MCP selection and inference parameters. Save writes only to the preset library. Apply to Launcher updates the launch settings and returns to the launcher on success without restarting the service.
- Fill Editor puts the recommended context and settings into the draft. Save Recommendation as Preset creates a separate, uniquely named preset using the draft model, adapter and tools. To test unsaved changes, select the editor draft in Model Benchmark.
- Built-ins keep the current model and adapter, cap the context to the supported limit and skip missing tools. Chat uses 8K, coding 32K, document analysis 128K with Q4 KV, and fast inference and background gaming use 4K without tools. Gaming uses two threads and zero GPU layers. The engine may still allocate some VRAM.
- Rename a custom preset by editing the name and saving changes. Copy, delete and revert are available. Built-ins can only be saved as copies. Legacy presets in presets.json inherit saved model tuning where missing. Resolve missing dependencies before applying a custom preset.
- Estimates use GGUF shards, LoRA, attention layers, Q8_0 KV and 1 GiB overhead, leaving 2 GiB of VRAM free. The launcher shows both model demand and projected system usage. KV is counted once when known and follows layer placement across GPU and host memory. Restart estimates subtract the current engine’s working set and dedicated VRAM first. Unreliable totals are marked unknown. Hover for projected free capacity. Hybrid architectures, memory mapping, lazy loading and MCP affect actual usage. Estimates never block launch.
- 日志中心 filters by source, errors and keyword and copies matching events. Manager events rotate at about 1 MiB with one backup in data/logs/manager.log. Chat content and raw engine output are not collected. Review paths and sensitive details before sharing errors.

### Embedded chat

Start the service, then select 聊天 in the sidebar or 打开聊天 on the launcher to load the local llama.cpp UI without Chrome. WebView2 loads on demand. Switching panels retains the page. Releasing the chat, stopping the service or exiting closes the page and may discard unsent text. Releasing the page keeps inference running. The shared data/chat folder contains private browser data separate from your regular browser. External navigation and popups are restricted. 浏览器打开 opens your default browser explicitly.

The build downloads the pinned WebView2 SDK from NuGet, verifies SHA-256 and caches it in obj. Microsoft Edge WebView2 Runtime is required for embedded chat.

### Session management

Drag either sidebar’s right edge to resize it or double-click the edge to reset it. The top-left button toggles icon-only navigation. Navigation starts at 194 units, with a minimum of 168 and a collapsed width of 64. The chat sidebar starts at 200 CSS pixels and can shrink to 160. Each sidebar remembers its width and expansion state independently, subject to available space.

In embedded chat, toggle the secondary sidebar with 会话列表 (Ctrl+B). It starts expanded on wide windows, supports resizing and uses a drawer on small screens. In narrow or detached windows, drag the open drawer’s right grip to resize it. It shares the desktop width preference and is capped at 80% of the viewport. Use ＋ 新会话 (Ctrl+Shift+O) to start a chat, 搜索会话 (Ctrl+K) to search, and the conversation menu to rename, archive or delete. The installed Llama Chat handles these actions using its existing local history.

On Windows, PyPI MCP launchers explicitly load their private pywin32 extensions and DLLs while retaining Python isolation.

### MCP context estimates and on-demand tools

The launcher estimates the combined cost of selected MCP definitions. Hover over a server for its individual estimate. After startup the local template and tokenizer measure tool groups. Numeric costs are cached in config/tool-costs.json. Unmeasured tools and cross-model estimates are indicated. History, system text and output need additional space.

Embedded chat defaults to on-demand filtering. English and Chinese keywords and tool names in the latest user message rank up to ten tools from the page's existing selection. Local token checks include history and reserve about 20% of the context (512–2048 tokens) for output. No match sends no tools. A tokenizer failure skips candidates and is indicated. History is never trimmed. Select all or off instead in the chat toolbar. The mode persists in config/tool-mode.txt. Existing permissions remain in place. MCP processes still start with the service. Browser and API clients are unaffected.
