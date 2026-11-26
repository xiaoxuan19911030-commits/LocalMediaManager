<p align="center">
  <img src="assets/brand/lmm-logo-light.svg" width="560" alt="Local Media Manager">
</p>

<p align="center">
  本地优先的跨端媒体库管理器 · 支持 Windows 独立桌面端、通用 NAS Docker Compose 与飞牛 fnOS。
</p>

<p align="center">
  <a href="https://github.com/xiaoxuan19911030-commits/LocalMediaManager/releases"><img alt="Release" src="https://img.shields.io/github/v/release/xiaoxuan19911030-commits/LocalMediaManager?include_prereleases&style=flat-square"></a>
  <a href="https://github.com/xiaoxuan19911030-commits/LocalMediaManager/actions/workflows/ci.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/xiaoxuan19911030-commits/LocalMediaManager/ci.yml?branch=main&style=flat-square&label=build"></a>
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows%20%7C%20Docker%20%7C%20fnOS-2563eb?style=flat-square">
  <a href="LICENSE"><img alt="GPL-3.0-only" src="https://img.shields.io/badge/license-GPL--3.0--only-7c3aed?style=flat-square"></a>
</p>

## 简介

**Local Media Manager（LMM）** 是一个本地优先的私人影片库与多媒体资料管理平台，采用统一的 .NET 8 Server API + React 19 / Material UI 9 前端架构，提供：

- 现代化的影片墙、仪表盘、高级搜索、详情页与多库统一去重身份（`Movie` + 多 `MediaFile`）。
- 收藏、五星评分、自定义标签、演员资料、NFO 读写与智能重命名规则。
- 基于 SQLite（校验和迁移 `SchemaMigrations`）的独立数据库，自动备份与计划恢复。
- 可选本地 AI 人脸/人物检测（ONNX / YuNet）与 FFmpeg 智能截图池、预览图、动态 GIF 封面。
- **三种运行方式共享同一套核心服务**：
  1. **Windows 独立桌面端**：开箱即用，自带自包含后端运行库，无需预装 .NET Runtime。
  2. **通用 NAS / Docker Compose**：一套标准 `docker-compose.yml` 即可在飞牛 Docker、群晖、绿联、威联通、Unraid 或任意 Linux 主机运行。
  3. **飞牛 fnOS 原生包（FPK）**：集成 fnOS 应用中心、共享目录授权管理与轻量网关代理。

---

## 快速开始

### 1. Windows 独立桌面端（无需额外运行时）

1. 从 Release 下载并安装 `Local Media Manager_<版本>_x64-setup.exe`。
2. 首次启动会自动初始化本地数据库与数据目录（位于 `%LOCALAPPDATA%\local.media.manager\数据`），可直接建立媒体库、扫描、播放（调用系统默认或自定义播放器）与标签管理。
3. **可选能力说明**：
   - **FFmpeg 截图 / 预览图 / GIF**：未安装 FFmpeg 时会自动检测并**默认关闭**截图插件（不影响扫描、播放与刮削）。如需开启，可在「设置 → 插件中心 → FFmpeg 截图工具」点击「下载 FFmpeg」获取官方 Windows 构建（`ffmpeg.exe` 与 `ffprobe.exe`），放入软件的 `plugins\ffmpeg` 目录或在设置中选择 `ffmpeg.exe`，点击「重新检测」后开启即可。
   - **外部刮削源与代理**：默认仅开启内置直连数据源（JavBus）；[Amane](https://github.com/sqzw-x/amane) / [MetaTube](https://github.com/metatube-community/metatube-sdk-go) 与代理工具均**独立运行在软件目录之外**（不要放进 LMM 安装目录或 `plugins`），部署后直接在「设置 → 插件中心」填写服务地址 / HTTP 代理（`http://` 或 `https://`）并按需开启即可。
4. **连接 NAS Server（可选）**：可在「设置 → 数据服务器」切换为 `Docker / NAS Server`，输入 NAS 的 Remote Edge 地址（例如 `https://<NAS_IP>:47931`）实现局域网无缝访问与本地播放器直推；首次通过 HTTPS 连接时，点击页面中的 **「下载 NAS 证书」**（或浏览器访问 `https://<NAS_IP>:47931/ca.crt`）并将 `lmm-local-ca.crt` 安装到 Windows「受信任的根证书颁发机构」即可（装一次管 20 年；单机模式与 NAS 网页版不需要证书）。

### 2. 通用 NAS / 标准 Docker Compose 部署

适用于飞牛 Docker、群晖 Container Manager、绿联、威联通、Unraid 或通用 Linux 主机：

- 编排文件与完整说明见 [deploy/docker/docker-compose.yml](deploy/docker/docker-compose.yml) 与 [deploy/docker/README.md](deploy/docker/README.md)。
- 只需挂载数据目录（`/data`）、TLS 证书目录（`/certs`）以及任意多个媒体目录到 `/media-roots/<名称>`：
  ```yaml
  volumes:
    - /volume1/docker/lmm/data:/data
    - /volume1/movies:/media-roots/movies
    - /volume2/videos:/media-roots/videos
  ```
- 启动后访问：
  - Web 界面：`http://<NAS_IP>:8088`
  - Windows 桌面远程连接：`https://<NAS_IP>:47931`
- 容器镜像已内置 Debian/glibc + FFmpeg 运行层，无需手工安装 FFmpeg。

### 3. 飞牛 fnOS 原生应用（FPK）

- 参考 [fnos/app/docker/docker-compose.yaml](fnos/app/docker/docker-compose.yaml) 与 [deploy/docker/README.md](deploy/docker/README.md) 进行离线镜像导入 + FPK 安装。
- 在 fnOS 中授权媒体目录时，请前往 **fnOS 应用设置 → 访问权限** 勾选需要管理的存储空间根目录，并**在应用中心重启一次应用**使挂载生效。

---

## 架构概览

```text
Windows Desktop (Tauri 2) / Web Browser (Nginx Gateway)
                    │
        authenticated API / LAN HTTPS Edge
                    ▼
     LocalMediaManager.Bridge (.NET 8)
       ├── SQLite Database v1 + Checksummed Migrations
       ├── Library Scan / Organizer / Metadata Providers
       └── Image Assets / FFmpeg Pool / ONNX (YuNet)
```

---

## 本地开发与构建

### 环境要求

- Windows 10/11 x64
- Node.js + pnpm 11
- .NET 8 SDK
- Rust 工具链与 MSVC Build Tools（含 VS C++ 构建工具）
- Docker Desktop（仅构建 Linux/NAS 镜像或运行 fnOS 回归测试时需要）

### 常用命令

```powershell
pnpm install --frozen-lockfile

# 前端与自动化验证
pnpm build:web
dotnet test backend/LocalMediaManager.Bridge.Tests/LocalMediaManager.Bridge.Tests.csproj -c Release
dotnet test remote-edge/LocalMediaManager.RemoteEdge.Tests/LocalMediaManager.RemoteEdge.Tests.csproj -c Release
cargo test --manifest-path src-tauri/Cargo.toml --lib

# 构建 Windows 自包含安装包
pnpm bridge:publish
pnpm migration:publish
pnpm tauri:build

# 构建固定 FFmpeg 运行层与 NAS 镜像（需 Docker）
pwsh -NoProfile -File tools\build-lmm-runtime.ps1
docker compose -f deploy/docker/docker-compose.yml -f deploy/docker/docker-compose.build.yml build
```

---

## 文档导航

- [知识库入口](INDEX.md)
- [项目系统说明书](PROJECT.md)
- [关键架构决策记录](DECISION_LOG.md)
- [AI 与贡献者开发规范](AGENTS.md)
- [通用 Docker Compose 部署说明](deploy/docker/README.md)
- [贡献指南](CONTRIBUTING.md)
- [安全策略](SECURITY.md)

## 数据安全原则

- Schema 变更严格通过编号并带校验和的 SQLite Migration 执行。
- 删除影片/重复项/缺失清理等危险操作一律提供预览（Preview）与二次确认（Confirm）。
- 用户手工编辑的评分、收藏、自定义标签、锁定封面与用户 NFO 优先级高于自动同步结果。
- 未配置外部刮削源或 FFmpeg 时，只影响对应扩展功能，不影响核心媒体库浏览与播放。

## 开源协议

本项目基于 [GPL-3.0-only](LICENSE) 协议开源。第三方组件与致谢声明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。
