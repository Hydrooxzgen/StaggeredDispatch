# StaggeredDispatch（错峰发车）

A native **Cities: Skylines II** mod for full-lifecycle transit spacing: staggered depot dispatch, shared-depot pacing, first-stop turnaround protection, dynamic station unbunching, and per-line configuration in the Options UI.

一个用于《**都市：天际线 2 (Cities: Skylines II)**》的原生模组，提供**出库错峰 + 同车库跨线错峰 + 首站掉头避让 + 站台动态防串车 + 单线路独立配置**的全链路防扎堆、防顶牛解决方案。

[中文说明](#中文说明) | [English](#english) | [Paradox Mods 下载 (ID: 172011)](https://mods.paradoxplaza.com/mods/172011/Windows)

[![Paradox Mods](https://img.shields.io/badge/Paradox%20Mods-Staggered%20Dispatch%20(172011)-blue)](https://mods.paradoxplaza.com/mods/172011/Windows)

---

## 中文说明

### 简介
在原版《都市：天际线 2》中，公共交通线路常出现三大痛点：新建或加车时车库同一秒把所有车放出堵死门口；首站为折返/掉头站时新车与回程车迎面顶牛；车辆上路后受红绿灯影响追尾串车。

**StaggeredDispatch** 基于游戏原生 ECS `GameSystemBase` 与 `IMod` 接口开发（无需 BepInEx 或 Harmony 补丁），**不删除任何车辆、不修改 `.cok` 存档结构**，从出库到途中站台全链路保持均匀间距，并支持在设置菜单中为每条线路独立配置规则。

### 功能特性
- **两种单线发车触发模式**（修改后**立即生效**，无需重启）：
  - **自动按离站识别（默认）**：追踪上一班已发出的车辆，等它**完成上下客/掉头并离开第 `N` 站**（`1 ~ 10` 站可调）后，再自动放行下一辆车，避免车还在站台掉头就急着放新车。
  - **固定时间间隔**：每条交通线路两次连续发车之间强制保留最小冷却时间（`5 ~ 120` 秒，默认 `15` 秒）。
- **车库与首站防堵**：
  - **同车库跨线路错峰（默认开启）**：多条线路共用同一个车库时，不同线路之间也会保持最小出库间隔（`2 ~ 60` 秒，默认 `5` 秒）。
  - **车库出口拥堵暂缓（默认开启）**：车库出口 `100` 米内有本车库车辆持续被堵（排除等红灯、限速礼让与正常停站）时，暂缓该车库所有线路发车，出口疏通后恢复。
  - **首站 / 掉头站占用避让（默认开启）**：放车前自动检测首站（含轨交掉头区）是否正被本线回程车或同轨车辆占用，若占用则先留在车库里等待，彻底避免进站顶牛且无需删车。
- **共享枢纽跨线智能调度（v1.3.0 新增，默认开启）**：
  - 自动识别共用同一座换乘站/枢纽的多条同类型线路（例如 4 条地铁共用一个枢纽站，哪怕来自不同车辆段），无需手动绑定。
  - 统一协调跨线发车间隔（`3 ~ 60` 秒，默认 `10` 秒），多线同时申请发车时优先放行车辆更少的线路。
  - **枢纽咽喉拥堵暂缓**：枢纽周围 `150` 米咽喉区有任意关联线路车辆持续受阻时，暂缓关联线路继续出库；停站防串车时若关联线路来车靠近，也会提前腾出站台。
- **站台动态防串车（默认开启）**：
  - 根据线路理论发车间隔与各站上次离站时间，发现后车追太近时柔和延长 `PublicTransport.m_DepartureFrame`（目标比例 `40% ~ 95%`，单站最长等待 `5 ~ 60` 秒）。
  - **防堵安全阀**：车辆满载（`Full`）、后方有车被挡住或同线后车即将进站时，**立即取消剩余等待提前发车**。
- **单线路独立配置（设置页第二个标签页）**：
  - 自动列出当前存档所有公交/电车/地铁/火车/轮船/飞机线路（带 `★` 表示已设独立规则）。
  - 可单独开启/关闭某条线路、切换触发模式、调节站数/秒数、控制首站避让与站台防串车；数据按城市保存在 `ModsData\StaggeredDispatch\LineOverrides.json`，卸载 Mod 零存档残留。
- **多语言支持**：内置简体中文（`zh-HANS`）、繁体中文（`zh-HANT`）与英文（`en-US`）。

### 安装方法

#### 方式一：Paradox Mods 一键订阅（推荐）
* 前往 Paradox Mods 官方页面订阅并启用（Mod ID：`172011`）：
  👉 https://mods.paradoxplaza.com/mods/172011/Windows
* 也可直接在《都市：天际线 2》游戏内 **Paradox Mods** 或 **Skyve** 中搜索 `Staggered Dispatch` 订阅启用。

#### 方式二：手动本地安装
1. 运行构建并在项目目录传参启用本地部署（或手动复制 `StaggeredDispatch.dll` 到本地模组目录）：
   ```powershell
   dotnet build -c Release -p:DeployLocalMod=true
   ```
   目标路径：`%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\StaggeredDispatch\StaggeredDispatch.dll`
2. 启动《都市：天际线 2》。
3. 打开 **设置选项 -> StaggeredDispatch 错峰发车** 即可调整「全局默认」或切换到「单线路独立配置」标签页。

### 项目结构
- `Mod.cs`：原生 `IMod` 入口，负责加载全局设置、单线覆盖存储、多语言字典与调度系统。
- `LineConfig.cs`：按城市与线路键存储于 `ModsData\StaggeredDispatch\LineOverrides.json` 的单线独立配置持久化模块。
- `Setting.cs`：基于 `ModSetting` 的双标签页游戏内设置界面与 `zh-HANS` / `zh-HANT` / `en-US` 翻译。
- `StaggeredDispatchSystem.cs`：挂载在 `TransportVehicleDispatchSystem` 之前的 `GameSystemBase`，实现离站追踪、跨线车库错峰、车库出口拥堵检测、首站占用避让与站台动态防串车。
- `StaggeredDispatch.csproj`：项目配置（默认编译不自动覆盖本地 `Mods\`，传 `-p:DeployLocalMod=true` 时才本地部署）。

### 开源协议
本项目基于 [LICENSE](LICENSE)（GNU Affero General Public License v3.0）开源。

---

## English

### Overview
**StaggeredDispatch** is a native **Cities: Skylines II** `IMod` built directly on top of the game's ECS `GameSystemBase` (no Harmony patches or BepInEx required, zero custom save components). It keeps transit vehicles evenly spaced from depot spawn through every stop—preventing depot gridlock, stop #1 turnaround collisions, and route bunching—with full per-line overrides right inside the Options UI.

### Features
- **Per-Line Dispatch Trigger Modes** (live-configurable, no restart required):
  - **Auto (By Stops Departed) [Default]**: Tracks the latest dispatched vehicle and waits until it finishes boarding/turning around and **departs** the `N`-th stop (`1–10` stops configurable).
  - **Fixed Time Interval**: Enforces a minimum cooldown (`5–120` seconds, default `15s`) between dispatches on the same route.
- **Depot & First-Stop Protection**:
  - **Cross-Line Shared Depot Staggering (Default On)**: Enforces a minimum dispatch interval (`2–60s`, default `5s`) across lines sharing the same depot.
  - **Depot Exit Congestion Hold (Default On)**: Holds dispatches from a depot when one of its vehicles is blocked within `100 m` of the depot exit (excluding red lights, speed limits, and station boarding).
  - **First-Stop / Turnaround Occupancy Hold (Default On)**: Holds new dispatches when a returning vehicle or same-rail vehicle is occupying the line's first stop / turnaround area, preventing head-on jams without deleting vehicles.
- **Shared Hub Smart Dispatch (v1.3.0, Default On)**:
  - Automatically discovers transit hubs/stations shared by 2+ lines of the same type (even when dispatched from different depots)—no manual grouping required.
  - Coordinates cross-line hub intervals (`3–60s`, default `10s`) and prioritizes lines with fewer active vehicles when multiple lines request dispatches together.
  - **Hub Throat Congestion Hold & Platform Yield**: Pauses dispatches for all peer lines when a peer vehicle is continuously blocked within `150 m` of the hub throat, and releases station unbunching holds early when a peer-line vehicle approaches.
- **Dynamic Station Unbunching (Default On)**:
  - Compares actual stop departure headway against `TransportLine.m_VehicleInterval` and gently extends `PublicTransport.m_DepartureFrame` (`40%–95%` target headway, `5–60s` max hold).
  - **Safety Releases**: Releases immediately when `Full`, when a vehicle behind is blocked, or when another vehicle on the same line approaches the stop.
- **Per-Line Independent Config (2nd Options Tab)**:
  - Dynamic dropdown of all active transit lines in the loaded city (`★` marks customized lines).
  - Override enabled state, mode, stops/interval, first-stop hold, and station unbunching per line—persisted per city in `ModsData\StaggeredDispatch\LineOverrides.json`.
- **Multi-Language Support**: `en-US`, `zh-HANS`, and `zh-HANT`.

### Installation

#### Option 1: Paradox Mods (Recommended)
* Subscribe on the official Paradox Mods page (Mod ID: `172011`):
  https://mods.paradoxplaza.com/mods/172011/Windows
* Or search for `Staggered Dispatch` directly in the in-game **Paradox Mods** browser or **Skyve**.

#### Option 2: Manual Local Installation
1. Build with local deployment enabled (or copy `StaggeredDispatch.dll` manually):
   ```powershell
   dotnet build -c Release -p:DeployLocalMod=true
   ```
   Target path: `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\StaggeredDispatch\StaggeredDispatch.dll`
2. Launch **Cities: Skylines II**.
3. Open **Options -> StaggeredDispatch** to configure **Global Defaults** or switch to the **Per-Line Config** tab.

### Project Structure
- `Mod.cs`: Native `IMod` entry point loading settings, per-line override store, localization, and ECS system.
- `LineConfig.cs`: Save-safe per-city, per-line override persistence in `ModsData\StaggeredDispatch\LineOverrides.json`.
- `Setting.cs`: Two-tab `ModSetting` Options UI with dynamic line dropdown and `zh-HANS` / `zh-HANT` / `en-US` translations.
- `StaggeredDispatchSystem.cs`: ECS `GameSystemBase` running before `TransportVehicleDispatchSystem`.
- `StaggeredDispatch.csproj`: Project file (`DeployMod` runs only when `-p:DeployLocalMod=true` is specified).

### License
Licensed under the [LICENSE](LICENSE) (GNU Affero General Public License v3.0).
