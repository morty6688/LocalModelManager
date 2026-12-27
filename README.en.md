# Local Model Manager

[中文](README.md)

A Windows WPF launcher for local llama.cpp inference and the MCP tools used by its chat page.

## Quick start

Download the Windows x64 ZIP from [Releases](https://github.com/morty6688/LocalModelManager/releases), extract it to a writable folder and run LocalModelManager.exe. Install .NET Framework 4.8, WebView2 Runtime and Python 3.12 or newer on PATH. Install the engine and CUDA libraries under Runtime, then download or select a GGUF under Model Management. Some MCP servers require Node.js.

The archive includes a clean deployment folder. Models, the inference engine and personal data are excluded. Preserve your existing deployment folder when upgrading. A command-line path or Qwen.path takes precedence. Run .\package.ps1 to build the archive.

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

Open MCP 管理 in the sidebar. Search MCP Registry for local stdio packages, search npm directly or look up an exact PyPI name. Check the package, publisher, version and permissions before installing. Select the new entry on the launcher to enable it on the next service start. Installation alone never restarts the service. A registry listing is not a security review. Install only trusted packages.

MarkItDown registers its conversion tool before loading ONNX Runtime and other converters to avoid discovery timeouts. The first conversion may take several extra seconds.

The installer uses local Node.js / npm with lifecycle scripts disabled or Python / uv (pip fallback) with wheels only. PyPI defaults to its official index. Choose package mirrors in Settings. Remote-only servers, packages requiring builds and ambiguous entry points are unsupported. Check stdio support for direct package results. If arguments or credentials are needed, edit the entry's args or env in mcp\available.json under the configuration directory and reopen the manager before enabling. Packages go to mcp\servers under the shared folder, or data\mcp-servers if the original MCP folder was left behind.

### Installed MCP management

Open MCP 管理 → 已安装 → 推荐安装 for task-based suggestions. Already installed tools are marked and cannot be installed twice. Select several tools and click 安装所选 (Install selected) to review and confirm once. Tools install in selection order. Failed items stay selected with a reason for retry. Review the package name, registry and version before confirming. Downloads follow your source preferences. Enable new tools separately in the launcher.

MCP 管理 opens on the leftmost 已安装 (Installed) tab by default, showing installed versions and saved selections. Settings → MCP 更新策略 controls MCP checks independently of runtime updates. Opening Installed checks once per local calendar day by default. Weekly reuses results for seven days. Manual reads only local data. Results persist across restarts. Check for updates always forces a fresh query. Use 全部更新 (Update all) to review the proposed versions and confirm. Updates run sequentially. A failed download leaves the previous version in place and the batch continues. Hover over failed rows for details and retry remaining updates. Refresh reads the local catalog. Check for updates compares npm, PyPI and GitHub releases without installing them. Local scripts such as Web Search are maintained manually. Stop the model before changing an active tool. Updates and uninstalls require confirmation.

Updates verify a separate installation before switching the configuration, preserving arguments, environment variables and the read-only Filesystem / Git adapters. Uninstall removes the registration and dedicated installation directory. Shared npm dependencies, local scripts, download caches and separately stored memory data remain. Back up personal files in a dedicated installation directory before uninstalling.

## Performance dashboard

The launcher shows theoretical estimates alongside a projection from measured usage. Every 10 seconds while ready, it tracks the sample with the highest combined engine working set and dedicated VRAM for each model, adapter, context, engine and GPU. The projection adds current background usage. Hover for the timestamp. A measured peak does not imply a full context. Shared data/resource-history stores readings without conversation content.

Settings → 性能监控 independently controls page file usage, committed memory and paging rates. All three are visible by default. Page file usage refreshes every five seconds. Page input/output rates include mapped files. 拆出聊天 moves the current chat into a separate window and opens the dashboard. On the primary display, the windows tile side by side when there is enough space. Use 放回主窗口 or close the chat window to dock it again.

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

### Launch presets, estimates and logs

- Choose a built-in chat, coding or document preset and click 应用. Built-ins retain the model and edition, cap context at the model limit and skip missing tools. 保存为预设 stores model, edition, context and MCP selection in config/presets.json. Overwrite by name or delete a custom preset. Missing dependencies prevent custom presets from applying. Applying never restarts inference.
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
