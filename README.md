# StaggeredDispatch（错峰发车）

A native **Cities: Skylines II** mod that prevents all transit vehicles on a newly created or scaled-up line—or across multiple lines sharing the same depot—from spawning simultaneously and clogging depot exits.

一个用于《**都市：天际线 2 (Cities: Skylines II)**》的原生模组，用于防止新建线路、增加配车或多条线路共用同一车库时车辆一窝蜂同时出库，从而避免车库门口与路口堵死。

[中文说明](#中文说明) | [English](#english) | [Paradox Mods 下载 (ID: 172011)](https://mods.paradoxplaza.com/mods/172011/Windows)

[![Paradox Mods](https://img.shields.io/badge/Paradox%20Mods-Staggered%20Dispatch%20(172011)-blue)](https://mods.paradoxplaza.com/mods/172011/Windows)

---

## 中文说明

### 简介
在原版《都市：天际线 2》中，新建一条公交/有轨电车/地铁等公共交通线路或一次性调高配车数时，车辆段/车库会在短时间内连续响应所有发车请求；此外，当多条线路共用同一个车库时，各条线路也会在同一时间挤出车库大门，直接堵死车库出口和附近路口。

**StaggeredDispatch** 基于游戏原生 ECS `GameSystemBase` 与 `IMod` 接口开发（无需 BepInEx 或 Harmony 补丁），在 `TransportVehicleDispatchSystem` 执行前对发车请求进行智能限流，支持**按上一班车到达站点数自动识别发车**、**固定时间间隔发车**以及**同车库跨线路错峰与出口拥堵暂缓**。

### 功能特性
- **两种单线发车触发模式**（在游戏 **设置选项 -> StaggeredDispatch 错峰发车** 中实时切换，无需重启）：
  - **自动按站点识别（默认）**：自动追踪上一班已发出的车辆，待其离开车库并到达第 `N` 站（可在 `1 ~ 10` 站之间调节，例如设为 `1` 表示到达下 1 站后发下一辆，设为 `2` 表示到达下 2 站后发下一辆）后，自动放行下一辆车。
  - **固定时间间隔**：每条交通线路两次连续发车之间强制保留最小冷却时间（`5 ~ 120` 秒滑块可调，默认 `15` 秒，1 倍速下约 `60` 模拟帧/秒）。
- **同车库跨线路错峰与出口防堵（新特性）**：
  - **同车库跨线路错峰（默认开启）**：多条线路共用同一个车库（如轻轨/公交车库）时，不同线路之间也会保持最小出库间隔（`2 ~ 60` 秒可调，默认 `5` 秒），避免多条线路的首车同一秒堵在车库大门口。
  - **车库出口拥堵暂缓（默认开启）**：自动识别车库出口 100 米范围内是否有本车库车辆持续被堵（排除等红灯、限速礼让与站台上下客），出口拥堵期间自动暂缓该车库所有线路的发车，待路口疏通后恢复放行。
- **首车立即发车（可选）**：当线路当前在途车辆数为 `0` 时，第 1 辆车无需等待即可立即出库（若开启同车库跨线路错峰，则仍会遵守车库级跨线错峰与出口防堵）。
- **原生游戏内设置界面**：提供总开关、模式选择、条件显示的站数/秒数滑块、车库跨线路调度设置、调试日志开关与一键恢复默认按钮，**修改后立即生效**。
- **多语言支持**：内置简体中文（`zh-HANS`）、繁体中文（`zh-HANT`）与英文（`en-US`）界面翻译。

### 安装方法

#### 方式一：Paradox Mods 一键订阅（推荐）
* 前往 Paradox Mods 官方页面订阅并启用（Mod ID：`172011`）：
  👉 https://mods.paradoxplaza.com/mods/172011/Windows
* 也可直接在《都市：天际线 2》游戏内 **Paradox Mods** 或 **Skyve** 中搜索 `Staggered Dispatch` 订阅启用。

#### 方式二：手动本地安装
1. 将编译好的 `StaggeredDispatch.dll` 复制到游戏本地模组目录：
   ```text
   %USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\StaggeredDispatch\StaggeredDispatch.dll
   ```
2. 启动《都市：天际线 2》。
3. 打开 **设置选项 -> 左侧列表 -> StaggeredDispatch 错峰发车** 即可切换发车模式或调整站数/间隔/车库调度选项。

### 从源码构建
- **环境要求**：.NET SDK（支持 `netstandard2.1`）以及已安装的《都市：天际线 2》。
- 如果你的游戏安装目录不是 `E:\SteamLibrary\steamapps\common\Cities Skylines II`，请先修改 `StaggeredDispatch.csproj` 中的 `<ManagedDir>` 路径。
- 在项目根目录运行：
  ```powershell
  dotnet build -c Release
  ```
- 构建成功后，MSBuild 的 `DeployMod` 目标会自动将 `StaggeredDispatch.dll` 复制到本地 `Mods\StaggeredDispatch\` 目录。

### 项目结构
- `Mod.cs`：原生 `IMod` 入口，负责注册设置界面、多语言字典与调度系统。
- `Setting.cs`：基于 `ModSetting` 的游戏内选项页定义（支持按模式与开关动态显隐滑块）与简中/繁中/英文本地化文本。
- `StaggeredDispatchSystem.cs`：挂载在 `TransportVehicleDispatchSystem` 之前的 `GameSystemBase`，实现按线路的站点到达追踪、固定间隔冷却，以及同车库跨线路错峰与车库出口拥堵检测逻辑。
- `StaggeredDispatch.csproj`：项目配置与自动部署规则。

### 开源协议
本项目基于 [LICENSE](LICENSE)（GNU Affero General Public License v3.0）开源。

---

## English

### Overview
In vanilla **Cities: Skylines II**, creating a new transit line, scaling up a line's vehicle count, or assigning multiple lines to the same depot causes depots to dispatch vehicles back-to-back at once, frequently gridlocking depot exits and nearby intersections.

**StaggeredDispatch** is a native CS2 `IMod` built directly on top of the game's ECS `GameSystemBase` (no Harmony patches or BepInEx required). It runs immediately before `TransportVehicleDispatchSystem` to throttle consecutive `TransportVehicleRequest` dispatches per route and across lines sharing the same depot, supporting **automatic stop-arrival detection**, **fixed time intervals**, and **depot-exit congestion holds**.

### Features
- **Two Per-Line Dispatch Trigger Modes** (live-configurable under **Options -> StaggeredDispatch**, no restart required):
  - **Auto (By Stops Reached) [Default]**: Tracks the most recently dispatched vehicle on each route and automatically allows the next vehicle once it reaches the `N`-th stop (`1–10` stops configurable; e.g. `1` = dispatch after reaching the 1st stop, `2` = after the 2nd stop).
  - **Fixed Time Interval**: Enforces a configurable minimum cooldown between consecutive dispatches on the same route (`5–120` seconds slider, default `15` seconds, approx. `60` simulation frames per second at 1x speed).
- **Cross-Line Shared Depot Staggering & Exit Congestion Hold**:
  - **Cross-Line Depot Staggering (Enabled by Default)**: Enforces a minimum dispatch interval (`2–60` seconds slider, default `5` seconds) across different transit lines sharing the same depot so multiple first-vehicles do not spawn simultaneously at the depot exit.
  - **Depot Exit Congestion Hold (Enabled by Default)**: Detects when a depot's vehicle is blocked near the depot exit (within `100 m`, excluding red lights, speed limits, and station boarding) and holds new dispatches from that depot until the exit clears.
- **Immediate First Vehicle (Configurable)**: When a route currently has `0` active vehicles, the first vehicle skips per-line waiting (while still respecting shared depot staggering and exit congestion hold if enabled).
- **Native In-Game Options UI**: Master toggle, mode selector, context-sensitive stop/interval sliders, shared depot staggering controls, debug logging toggle, and reset-to-defaults button — all taking effect immediately.
- **Multi-Language Support**: Includes built-in localization for `en-US`, `zh-HANS`, and `zh-HANT`.

### Installation

#### Option 1: Paradox Mods (Recommended)
* Subscribe on the official Paradox Mods page (Mod ID: `172011`):
  https://mods.paradoxplaza.com/mods/172011/Windows
* Or search for `Staggered Dispatch` directly in the in-game **Paradox Mods** browser or **Skyve**.

#### Option 2: Manual Local Installation
1. Copy `StaggeredDispatch.dll` into your local Cities: Skylines II Mods folder:
   ```text
   %USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\StaggeredDispatch\StaggeredDispatch.dll
   ```
2. Launch **Cities: Skylines II**.
3. Open **Options -> StaggeredDispatch** to select the dispatch mode and adjust stops, intervals, or shared depot settings.

### Build from Source
- **Requirements**: .NET SDK (`netstandard2.1`) and a local installation of Cities: Skylines II.
- Update `<ManagedDir>` in `StaggeredDispatch.csproj` if your game is installed outside `E:\SteamLibrary\steamapps\common\Cities Skylines II`.
- Run:
  ```powershell
  dotnet build -c Release
  ```
- On a successful build, the `DeployMod` MSBuild target automatically copies `StaggeredDispatch.dll` to your local `Mods\StaggeredDispatch\` directory.

### Project Structure
- `Mod.cs`: Native `IMod` entry point handling settings registration, localization sources, and system scheduling.
- `Setting.cs`: `ModSetting` Options UI definition (with conditional visibility for mode-specific and depot-staggering options) and `zh-HANS` / `zh-HANT` / `en-US` translations.
- `StaggeredDispatchSystem.cs`: ECS `GameSystemBase` scheduled before `TransportVehicleDispatchSystem` to handle per-line stop-arrival tracking, fixed-interval cooldowns, cross-line shared depot staggering, and depot-exit congestion detection.
- `StaggeredDispatch.csproj`: Project configuration and post-build auto-deploy target.

### License
Licensed under the [LICENSE](LICENSE) (GNU Affero General Public License v3.0).
