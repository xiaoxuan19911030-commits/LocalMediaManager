# Local Media Manager 安装与配置指南

> 适用版本：`v3.1.6` · 支持 Windows 桌面端、飞牛 fnOS（x86_64）与通用 NAS Docker Compose

---

## 一、安装与启动

### 1. Windows 独立桌面端（单机开箱即用）
1. 运行 `Local Media Manager_<版本>_x64-setup.exe` 安装（软件已内置 `.NET 8` 运行环境，无需单独安装 .NET）。
   - 若系统弹出 SmartScreen 拦截提示，点击 **「更多信息 → 仍要运行」** 即可。
2. 首次启动会自动初始化数据目录（`%LOCALAPPDATA%\local.media.manager\数据`）；后续升级直接覆盖安装新版 `.exe`，数据与设置自动保留。
3. **运行环境提示（仅当双击无反应或提示缺少 DLL 时安装）**：
   - **Visual C++ 2015–2022 运行库（x64）**：[`vc_redist.x64.exe`](https://aka.ms/vs/17/release/vc_redist.x64.exe) · [微软官方说明页](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)
   - **Microsoft Edge WebView2 Runtime**（Win11 自带，部分旧版/精简 Win10 如离线安装可能需要）：[微软 WebView2 下载页](https://developer.microsoft.com/zh-cn/microsoft-edge/webview2/)
   - *FFmpeg 与 Docker Desktop 为可选增强组件，不安装也能正常启动和浏览（FFmpeg 可在软件内「设置 → 插件中心」点「下载 FFmpeg」获取）。*

### 2. 飞牛 fnOS（x86_64 专用）
> ⚠️ **必须严格按顺序执行**（本安装包不联网拉取镜像，先装 FPK 会报错拦截）：
1. **先导镜像**：打开飞牛 **「Docker → 本地镜像 → 添加/导入镜像」**，导入 `localmediamanager-images-<版本>.tar`（确认包含 `server` / `remote-edge` / `gateway` 三个对应版本镜像）。
2. **再装 FPK**：打开飞牛 **「应用中心 → 手动安装」**，上传 `localmediamanager-<版本>.fpk` 安装。*(跨版本升级前建议在「设置 → 数据与备份」先创建一次备份。)*
3. **授权目录并重启**：在飞牛 **「应用中心 → 本地媒体管理器 → 应用设置 / 文件访问权限」** 勾选你的媒体存储空间根目录，然后在应用中心执行一次 **「停用 → 启动」**，挂载目录即映射至容器 `/media-roots`。

### 3. 通用 NAS / Linux（Docker Compose）
使用仓库模板 `deploy/docker/docker-compose.yml`，修改持久化目录与媒体挂载路径（可挂多个，容器内统一放到 `/media-roots/<名称>`）：
```yaml
volumes:
  - /volume1/docker/lmm/data:/data
  - /volume1/movies:/media-roots/movies
  - /volume2/videos:/media-roots/videos
```
若使用离线镜像包先执行 `docker load -i <镜像包>.tar`，再执行 `docker compose up -d`。启动后浏览器访问 **`http://<NAS_IP>:8088`**。

---

## 二、Windows 桌面端连接 NAS（可选）

若想用电脑桌面端直接管理 NAS 端库并直推电脑本地播放器（PotPlayer / MPV 等）：
1. 在桌面端打开 **「设置 → 数据服务器」**，运行方式选 **`Docker / NAS Server`**，地址填 **`https://<NAS_IP>:47931`**。
2. **安装信任证书（仅首次需要，有效期 20 年）**：
   - 点击页面 **「下载 NAS 证书」**（或浏览器访问 `https://<NAS_IP>:47931/ca.crt` 放行提示后下载 `lmm-local-ca.crt`）；
   - 双击 `lmm-local-ca.crt` → **「安装证书」** → **「将所有的证书都放入下列存储」** → 选 **「受信任的根证书颁发机构」** 完成安装。
3. 点击 **「测试连接」** 并保存即可（Remote 仅限局域网访问，无需账号或设备配对）。*(网页版与纯单机模式无需安装证书。)*

---

## 三、建库选型与首次扫描

打开 **「媒体库 → 新建媒体库」**，按视频类型选择并指定文件夹：

| 媒体库类型 | 适用内容 | 说明 |
|---|---|---|
| **标准影片库** | 有标准番号的影片 | 自动提取番号并在线刮削资料、海报、演员与 NFO |
| **普通媒体库** | 无番号散片、自拍、主播录像等 | 不刮削，直接平铺展示；支持自动截图与手工选封面 |
| **文件夹媒体库** | 按人物/主题分目录打包的成套合集 | 不刮削，按顶层文件夹折叠为合集卡，点进可分季浏览 |

- **来源类型**：网络共享盘（SMB/映射盘）请选 **「远程挂载」**，断网或未挂载时会自动标离线并跳过清理，防误删数据。
- **开始导入**：建库后直接点 **「媒体库」** 页顶部的 **「增量扫描」**（支持多库一次总扫描，跨库移动文件也能保留原评分与标签）。

---

## 四、代理、刮削源与 FFmpeg 配置（`设置 → 插件中心`）

> ⚠️ 改动设置后务必点击页面底部的 **「保存」**，然后可去 **「设置 → 系统诊断 → 一键检测全部」** 确认各项显示可用。

### 1. 网络代理（外网刮削与图片下载）
- **Windows 单机**：代理软件开启系统代理后选 **「系统代理」**；或选 **「手动代理」** 填本地 HTTP 端口（如 `http://127.0.0.1:7890`）。
- **NAS Docker 版**：代理软件需开启 **「允许局域网连接」**，LMM 内选 **「手动代理」**，填 **`http://<代理所在机器IP>:<HTTP端口>`**。
- *注意：仅支持 `http://` 与 `https://`（不支持 `socks5://`）；所有 `127.0.0.1`、`192.168.x.x`、`10.x.x.x` 局域网服务会自动直连，不会被代理拦截。*

### 2. 内置刮削源（JavBus）与演员源
- **JavBus**：默认已启用，开箱即用。如默认域名连不上，展开点击 **镜像测速** 切换到最快可用域名即可；遇防爬提示再按需填入自己的 Cookie。
- **演员资料源（可选）**：按需在插件中心开启 **Minnano** / **Wikipedia JP** 补充演员头像与身高/罩杯等档案。

### 3. 可选外部刮削服务：Amane（AM）+ MetaTube（MU）
两者独立运行在 LMM 目录之外，装了 Docker（桌面端需装 Docker Desktop）可按下面方式一键拉起：

- **Windows 单机最省事入口**：装好并打开 **Docker Desktop** 后，直接在 LMM 桌面端 **「设置 → 插件中心 → 本机 Docker 刮削服务一键部署」** 点击 **「一键安装并接入」**，软件会自动在独立目录生成配置、拉起 Amane + MetaTube、读取 Amane Token 并回填保存（也支持直接导入 `.tar` 离线镜像包及启动/停止/更新）。
- 如果使用 **NAS** 或希望手工部署，请参考下方 Compose / CMD 方案：

<details>
<summary>方式 A：Docker Compose 一键同时部署 AM + MU（推荐，Windows / NAS 通用）</summary>

新建独立文件夹（如 `D:\LMM-Scrapers` 或 NAS `/volume1/docker/lmm-scrapers`，**不要放进 LMM 目录**），保存为 `docker-compose.yml`：

```yaml
name: lmm-scrapers

services:
  amane:
    image: ghcr.io/sqzw-x/amane:latest
    container_name: lmm-amane
    restart: unless-stopped
    ports:
      - "18086:8000"
    environment:
      AMANE_DATA_DIR: /data
      AMANE_LOG_DIR: /data/logs
      HTTP_PROXY: ${SCRAPER_PROXY:-}
      HTTPS_PROXY: ${SCRAPER_PROXY:-}
      NO_PROXY: localhost,127.0.0.1,host.docker.internal
      TZ: Asia/Shanghai
    extra_hosts:
      - "host.docker.internal:host-gateway"
    volumes:
      - ./amane-data:/data

  metatube:
    image: ghcr.io/metatube-community/metatube-server:1.4.0
    container_name: lmm-metatube
    restart: unless-stopped
    command: ["-dsn", "/config/metatube.db", "-db-auto-migrate"]
    ports:
      - "8080:8080"
    environment:
      PORT: "8080"
      HTTP_PROXY: ${SCRAPER_PROXY:-}
      HTTPS_PROXY: ${SCRAPER_PROXY:-}
      NO_PROXY: localhost,127.0.0.1,host.docker.internal
      TZ: Asia/Shanghai
    extra_hosts:
      - "host.docker.internal:host-gateway"
    volumes:
      - ./metatube-data:/config
```

1. **代理配置（可选）**：代理软件开「允许局域网连接」后，在同目录新建 `.env` 写入一行（把端口换成实际 HTTP 代理端口）：
   - Windows：`SCRAPER_PROXY=http://host.docker.internal:7890`
   - NAS：`SCRAPER_PROXY=http://<代理IP>:<HTTP端口>`
2. **启动**：Windows 在该目录执行 `docker compose up -d`；NAS 在 Docker → 项目导入此 Compose 启动。
3. **取 Token**：启动几秒后读取 `amane-data\token`（或 NAS 容器终端 `cat /data/token`）获得 Amane Token。

</details>

<details>
<summary>方式 B：Windows CMD 直接一键命令启动（需先打开 Docker Desktop）</summary>

```cmd
:: 1. 启动 Amane（如需代理在镜像名前加 -e HTTP_PROXY=http://host.docker.internal:7890 -e HTTPS_PROXY=http://host.docker.internal:7890）
docker run -d --name lmm-amane --restart unless-stopped -p 127.0.0.1:18086:8000 -v C:\LMM-Scrapers\amane-data:/data -e AMANE_DATA_DIR=/data -e AMANE_LOG_DIR=/data/logs -e TZ=Asia/Shanghai --add-host=host.docker.internal:host-gateway ghcr.io/sqzw-x/amane:latest

:: 2. 启动 MetaTube
docker run -d --name lmm-metatube --restart unless-stopped -p 127.0.0.1:8080:8080 -v C:\LMM-Scrapers\metatube-data:/config -e PORT=8080 -e TZ=Asia/Shanghai --add-host=host.docker.internal:host-gateway ghcr.io/metatube-community/metatube-server:1.4.0 -dsn /config/metatube.db -db-auto-migrate

:: 3. 等待几秒后查看 Amane Token
type C:\LMM-Scrapers\amane-data\token
```

</details>

- **填入 LMM（`设置 → 插件中心`）**：
  - **Amane**：打开开关 → 地址填 `http://127.0.0.1:18086/`（NAS 填 `http://<NAS_IP>:18086/`）→ 填入 Token → 测试通过。
  - **MetaTube**：打开开关 → 地址填 `http://127.0.0.1:8080/`（NAS 填 `http://<NAS_IP>:8080/`）→ 测试通过。

### 4. FFmpeg 截图与 GIF 工具
- **NAS 版**：镜像已内置 FFmpeg，开箱即用。
- **Windows 单机版**：未配置时默认关闭（不影响浏览与刮削）。如需自动截图与生成 GIF，可在 **「设置 → 插件中心 → FFmpeg 截图工具」** 下载官方 FFmpeg 构建，选中 `ffmpeg.exe` 路径后点 **「重新检测」** 并开启保存即可。

---

## 五、常见问题排查

1. **飞牛安装 FPK 失败报缺少镜像**：请先在飞牛 Docker 导入对应版本的 `.tar` 镜像包，确认 3 个镜像都存在后再装 FPK。
2. **飞牛已授权文件夹但在新建媒体库里看不到**：应用中心勾选目录权限后，需手动 **「停用 → 启动」** 重启一次应用。
3. **扫描完没自动刮削海报**：确认建库类型选的是 **「标准影片库」**，且 **「设置 → 媒体资源」** 已开启「扫描后自动同步」。
4. **外网刮削超时 / 裂图**：检查代理地址是否为 `http://`（不能填 `socks5://`），且 NAS 端代理软件已开「允许局域网连接」。
5. **桌面端连 NAS 报证书错误**：按第二节安装 `lmm-local-ca.crt` 到 Windows「受信任的根证书颁发机构」，装一次 20 年有效。
6. **数据备份在哪**：**「设置 → 数据与备份」** 可随时创建或校验备份包，也支持配置自动周期备份。
