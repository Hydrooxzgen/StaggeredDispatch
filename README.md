# StaggeredDispatch（错峰发车）

A native **Cities: Skylines II** mod that prevents all transit vehicles on a newly created or scaled-up line from spawning simultaneously and clogging depot exits.

一个用于《**都市：天际线 2 (Cities: Skylines II)**》的原生模组，用于防止新建线路或增加配车时车库将所有车辆同一秒放出，从而避免车库门口与路口堵死。

[中文说明](#中文说明) | [English](#english)

---

## 中文说明

### 简介
在原版《都市：天际线 2》中，新建一条公交/有轨电车/地铁等公共交通线路或一次性调高配车数时，车辆段/车库会在短时间内连续响应所有发车请求，导致大量车辆一窝蜂涌出，直接堵死车库出口和附近路口。

**StaggeredDispatch** 基于游戏原生 ECS `GameSystemBase` 与 `IMod` 接口开发（无需 BepInEx 或 Harmony 补丁），在 `TransportVehicleDispatchSystem` 执行前对同一线路的发车请求进行按间隔限流，实现平滑错峰发车。

### 功能特性
- **按线路错峰发车**：每条交通线路两次连续发车之间强制保留最小冷却时间（默认 **15 秒**，1 倍速下约 `60` 模拟帧/秒）。
- **首车立即发车（可选）**：当线路当前在途车辆数为 `0` 时，第 1 辆车无需等待间隔即可立即出库。
- **原生游戏内设置界面**：在游戏 **设置选项 -> StaggeredDispatch 错峰发车** 中可直接调节参数，**修改后立即生效**，无需重启游戏：
  - **启用错峰发车**：总开关（默认开启）
  - **发车间隔（秒）**：`5 ~ 120` 秒滑块调节（默认 `15` 秒）
  - **首车立即发车**：默认开启
  - **调试日志**：在游戏日志中输出放行/延迟记录（默认关闭）
  - **恢复默认设置**：一键重置所有参数
- **多语言支持**：内置简体中文（`zh-HANS`）、繁体中文（`zh-HANT`）与英文（`en-US`）界面翻译。

### 安装方法
1. 将编译好的 `StaggeredDispatch.dll` 复制到游戏本地模组目录：
   ```text
   %USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\StaggeredDispatch\StaggeredDispatch.dll
   ```
2. 启动《都市：天际线 2》。
3. 打开 **设置选项 -> 左侧列表 -> StaggeredDispatch 错峰发车** 即可启用或调整发车间隔。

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
- `Setting.cs`：基于 `ModSetting` 的游戏内选项页定义与简中/繁中/英文本地化文本。
- `StaggeredDispatchSystem.cs`：挂载在 `TransportVehicleDispatchSystem` 之前的 `GameSystemBase`，实现按线路的发车冷却逻辑。
- `StaggeredDispatch.csproj`：项目配置与自动部署规则。

### 开源协议
本项目基于 [LICENSE](LICENSE)（GNU Affero General Public License v3.0）开源。

---

## English

### Overview
In vanilla **Cities: Skylines II**, creating a new transit line or increasing a line's vehicle count causes depots to dispatch all assigned vehicles back-to-back at once, frequently gridlocking depot exits and nearby intersections.

**StaggeredDispatch** is a native CS2 `IMod` built directly on top of the game's ECS `GameSystemBase` (no Harmony patches or BepInEx required). It runs immediately before `TransportVehicleDispatchSystem` to throttle consecutive `TransportVehicleRequest` dispatches per route.

### Features
- **Per-Route Staggered Cooldown**: Enforces a configurable minimum interval between consecutive vehicle dispatches on the same transit route (default **15 seconds**, approx. `60` simulation frames per second at 1x speed).
- **Immediate First Vehicle (Configurable)**: When a route currently has `0` active vehicles, the first vehicle dispatches immediately without waiting.
- **Native In-Game Options UI**: Configurable directly under **Options -> StaggeredDispatch** with **live updates in-game** (no restart required):
  - **Enable Staggered Dispatch**: Master toggle (enabled by default)
  - **Dispatch Interval (Seconds)**: `5–120` second slider (default `15` seconds)
  - **Allow First Vehicle Immediately**: Enabled by default
  - **Debug Logging**: Logs deferred and allowed dispatch requests to the game log (disabled by default)
  - **Reset to Defaults**: Resets all settings back to default values
- **Multi-Language Support**: Includes built-in localization for `en-US`, `zh-HANS`, and `zh-HANT`.

### Installation
1. Copy `StaggeredDispatch.dll` into your local Cities: Skylines II Mods folder:
   ```text
   %USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\StaggeredDispatch\StaggeredDispatch.dll
   ```
2. Launch **Cities: Skylines II**.
3. Open **Options -> StaggeredDispatch** to configure the dispatch interval and toggles.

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
- `Setting.cs`: `ModSetting` Options UI definition and `zh-HANS` / `zh-HANT` / `en-US` translations.
- `StaggeredDispatchSystem.cs`: ECS `GameSystemBase` scheduled before `TransportVehicleDispatchSystem` to enforce per-route dispatch cooldowns.
- `StaggeredDispatch.csproj`: Project configuration and post-build auto-deploy target.

### License
Licensed under the [LICENSE](LICENSE) (GNU Affero General Public License v3.0).
