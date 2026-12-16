# WDC AI环境管家 26.12

一个面向 Windows 11 的轻量 WPF 工具，围绕 Microsoft **Windows Developer Config（WDC）** 管理开发环境：

- 自动读取本机版本，缓存上次结果，打开即可查看；
- 每行可单独刷新本机版本、检测官方更新、打开官方安装/更新入口；
- 支持把可迁移工具统一放到一个根目录（默认 `D:\AI\Tools`），原路径保留目录联接，旧路径继续有效；
- 可选把 pip、uv、npm、HuggingFace、PyTorch 缓存也指向该工具目录下的 `cache`。
- 顶部有“请我喝瓶矿泉水”入口：动态矿泉水瓶、微信/支付宝收款码和一句小提示，自愿支持。

> 本项目是独立的前端/管理器，不是 Microsoft 官方产品。安装与更新直接调用 Microsoft WDC 的官方入口，本程序不修改 WDC 源码。

![主界面](docs/screenshot-main.png)

## 覆盖的 27 个工具

全部 22 个 WDC 工作负载：

- 语言：TypeScript、Python、Java、.NET、PowerShell、Go、Rust、PHP、SQL Developer
- 桌面：WinForms、WinUI 3、WinAppCLI
- AI：CUDA、PyTorch、llama.cpp、Ollama、Foundry Local、ROCm、Intel AI、Local AI
- 系统：Comfort Shell、Calm OS

5 个自定义工具：Node.js、Git、FFmpeg、7-Zip、pnpm。

说明：

- Node.js 与 TypeScript 使用同一个 Node.js 安装，避免重复安装；
- Comfort Shell 对应 WDC 的 `wsl-comfort` 入口，并以 `-NonInteractive` 使用官方默认选项；
- Calm OS 对应 WDC 的完整工作站入口（`full/setup.ps1`）；单独的 standard/full 预设不重复列为主列表；
- 自定义工具通过 Winget 安装/更新（固定 `--scope machine`），因此会弹出管理员授权。

## 本地版本与在线更新检测

- 本机版本：灰色显示；未安装显示 `未安装`；已安装但没有可解析版本时显示 `已安装`。
- 在线最新版：检测到且比本机版本新时，以绿色追加显示，例如 `Python（3.13.14 / 3.13.18）`。
- 检测更新不会自动安装，必须点击该行的“安装/更新”。
- 大多数工具使用官网或 Winget 来源；以下工具暂不支持在线更新检测：`llama.cpp`、`ROCm`、`Comfort Shell`、`Calm OS`。
- Python 按本机当前 `主.次` 版本线检查，例如本机 3.13 就检查 3.13 的最新补丁版；WDC 的 Python 工作负载当前可能安装另一条版本线，这两个结果不做跨版本线比较。

## 工具目录与迁移

- 首选项只有“安装根目录”一个，每个工具在根目录下使用自己的子目录；没有单个工具的路径设置。
- 支持迁移的目录组：Python/uv、Node.js/TypeScript/npm、Java JDK、Go、Git、FFmpeg、7-Zip、pnpm。
- 迁移采用“移动 + 原路径目录联接（Junction）”的方式，PATH 和环境变量无需改动，旧路径仍然可以打开。
- 迁移前会检查源与目标是否重叠、目标目录是否冲突、源目录是否被进程占用、跨盘剩余空间是否足够。
- 单个目录迁移失败会回滚该目录；迁移记录、错误和结果写入：
  `%LOCALAPPDATA%\AIEnvManager2612\logs\migration.log`
- 不支持迁移的对象保持原位，例如 .NET SDK、PowerShell 运行时、WSL 内数据、Visual Studio、SQL Server、驱动以及各种 AI 模型/模型缓存；根目录选择窗口里也列出了当前支持项。
- 需要提示：迁移按目录逐个执行。同一分组里有多个目录时，如果后面某个目录失败，前面的目录可能已经迁移成功；失败的目录本身会回滚。再次应用目录会继续修复/迁移。
- 如果工具、文件正在运行或被占用，请退出对应程序后重试。

## 缓存目录选项（可选）

在“更改目录”窗口中可以勾选：

- 把 `PIP_CACHE_DIR`、`UV_CACHE_DIR`、`npm_config_cache`、`HF_HOME`、`TORCH_HOME` 指向 `<根目录>\cache\...`；
- 已有自定义缓存变量会被保留，不会被强制覆盖；
- 设置的是用户环境变量，新打开的终端/程序生效；已经存在的旧缓存不会自动搬移；
- 取消勾选会清除那些仍指向工具目录缓存路径的变量，然后恢复为未管理状态。

## 请我喝瓶矿泉水

顶部的“请我喝瓶矿泉水”按钮带有一只会冒气泡、轻轻晃动的动态矿泉水瓶。点击后会打开一个小窗口，里面写着：

> 如果它恰好帮到了你，欢迎请我喝瓶水。
> 不请也完全没关系，能为你省下一点折腾环境的时间，我就很开心了。
> 谢谢你的支持，愿你的开发环境少一点报错；再忙，也记得多喝水。

窗口内嵌了微信支付和支付宝收款码，仅用于自愿支持，不影响任何功能。

![矿泉水小窗口](docs/screenshot-water.png)

> 注意：收款码图片会随程序一起打包；如果发布到公开仓库，收款码也会公开显示。

## 运行与环境

- 系统：Windows 11 x64。
- 运行时：.NET 10 Desktop Runtime（默认发布为依赖运行时的单文件程序）。
- 安装/更新时需要管理员授权；Comfort Shell 按官方设计以普通用户权限启动，由 WDC 按其流程自行处理权限。
- 本程序自带的管理界面通常以标准权限运行；只有迁移、WDC 安装和 Winget 安装等动作需要提权。
- 如果网络受限，Winget 来源或 GitHub 下载可能失败；Winget 的命令行代理参数在此环境中需要管理员启用，本程序不擅自修改该设置。

## 构建

使用 .NET 10 SDK（包含 Windows Desktop 工作负载）构建：

```powershell
powershell -ExecutionPolicy Bypass -File .\publish.ps1
```

`publish.ps1` 会优先使用项目内 `.tools\dotnet\dotnet.exe`，没有时使用 PATH 中的 `dotnet`。

- 默认输出：`dist\WDC-AI-Env-Manager-26.12.exe`（依赖 .NET 10 Desktop Runtime 的单文件）；
- 需要不依赖本机运行时的版本时：

```powershell
powershell -ExecutionPolicy Bypass -File .\publish.ps1 -SelfContained
```

- 项目结构：
  - `src\DevEnvManager`：WPF 程序和核心服务；
  - `docs\screenshot-main.png`：界面截图；
  - `docs\screenshot-water.png`：矿泉水小窗口截图；
  - `.tools\dotnet`：开发时下载的本地 .NET 10 SDK，仅用于重新发布，不参与运行；确认不再修改源码时可删除，之后 `publish.ps1` 会改用系统安装的 .NET SDK。

## 数据与日志位置

- 设置、版本缓存、迁移记录：`%LOCALAPPDATA%\AIEnvManager2612\`
- 迁移日志：`%LOCALAPPDATA%\AIEnvManager2612\logs\migration.log`
- WDC 安装日志：由 WDC 写入 `%ProgramData%\CalmOS\` 下的工作负载日志（安装窗口退出后仍保留）。
- 数据目录的内部标识沿用 `AIEnvManager2612`，以便升级时继续使用已有设置和缓存。

## 已知限制

- WDC 的 WSL、Calm OS、Comfort Shell 等流程可能请求重启；重启后 WDC 自己负责续跑，本界面不会跨重启跟踪进度，需要稍后刷新本机版本。
- AI/CUDA/ROCm/OpenVINO 等检测与更新依赖硬件和显卡驱动，属于尽力而为；不是所有工作负载都能在本机可靠确认版本。
- 只对上述目录组做迁移；其他目录不会移动或删除。
- 自定义工具的安装范围固定为 machine；如果你之前已有同名的 per-user Winget 包，更新时可能需要先手动处理原包。
- 目录迁移对正在运行的程序只做基于可执行文件路径的占用检测；被其他方式占用的文件最终会由移动失败触发回滚。
- 在线检测的结果可能因上游官网/接口变化、限流或网络不可达而失败；失败不会改动本机版本显示或覆盖已检测出的更新。

## 许可证

本项目采用 MIT License，详见 [LICENSE](LICENSE)。
