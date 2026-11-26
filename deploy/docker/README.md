# Local Media Manager · 通用 NAS / Docker Compose 部署说明

本目录提供不依赖飞牛（fnOS）应用中心、适用于任意支持 Docker Compose 的 NAS / Linux 主机（群晖 Container Manager、绿联、威联通、Unraid、飞牛 Docker 等）的标准部署方案。

## 1. 目录规划建议

先在 NAS 上创建持久化目录并确认你的媒体目录路径，例如：

- 数据目录：`/volume1/docker/lmm/data`（保存数据库、配置、海报与截图）
- 证书目录：`/volume1/docker/lmm/tls`（保存 Remote Edge 局域网 HTTPS 证书）
- 媒体目录：`/volume1/movies`（可同时挂载多个，容器内统一放到 `/media-roots/<名称>` 下）

## 2. 修改并启动 `docker-compose.yml`

将 `deploy/docker/docker-compose.yml` 复制到你的 NAS 上（或配合 `.env` 变量），按需修改挂载路径：

```yaml
    volumes:
      - /volume1/docker/lmm/data:/data
      - /volume1/movies:/media-roots/movies
      - /volume2/videos:/media-roots/videos
```

然后启动：

```bash
docker compose up -d
```

- 容器启动时会自动扫描 `/media-roots/` 下的所有一级目录（无需手写哈希 ID 或环境变量）。
- 打开软件内的「媒体库 → 新建媒体库 → 选择文件夹」即可直接浏览 `/media-roots/movies`、`/media-roots/videos` 等目录。
- 容器镜像已内置 Debian/glibc + FFmpeg，开箱即用。

## 3. 访问方式

1. **Web 浏览器**：打开 `http://<NAS_IP>:8088`（端口可用环境变量 `LMM_WEB_PORT` 修改）。
2. **Windows 桌面端连接 NAS**：
   - 打开「设置 → 数据服务器」，选择 `Docker / NAS Server`；
   - 填写 `https://<NAS_IP>:47931` 并点击「测试连接」；
   - 首次连接按提示信任容器自签发的 20 年本地 CA 证书（位于 `/certs/lmm-local-ca.crt`）即可在局域网内稳定使用。

> Remote Edge 已内置 `LAN_ONLY` 访问控制，仅允许来自局域网/私网的请求，不要将其直接暴露到公网。

## 4. 离线镜像导入 / 源码构建

- **离线环境（或无法拉取 GHCR 时）**：如果你拿到了开发者提供的离线镜像包（例如 `localmediamanager-images-*.tar`），先在 NAS Docker 的「本地镜像」导入后再执行 `docker compose up -d`（必要时可为服务添加 `pull_policy: never`）。
- **从源码本地构建**：
  1. 构建前端：`pnpm build:web`
  2. 构建 FFmpeg 基础运行层：`pwsh -File tools\build-lmm-runtime.ps1`
  3. 使用构建覆盖文件启动：`docker compose -f deploy/docker/docker-compose.yml -f deploy/docker/docker-compose.build.yml up -d --build`
