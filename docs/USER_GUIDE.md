# Local Media Manager 安装与使用完整指南

> 零基础保姆级指南 · 支持 **Windows 独立桌面端** · **飞牛 fnOS** · **通用 NAS Docker Compose**

---

## 目录导航

- [快速选型：我该装哪一版？](#快速选型我该装哪一版)
- [一、安装与首次启动](#一安装与首次启动)
  - [1. Windows 纯电脑单机版](#1-windows-纯电脑单机版)
  - [2. 飞牛 fnOS 原生版（FPK）](#2-飞牛-fnos-原生版fpk)
  - [3. 通用 NAS（群晖 / 绿联 / 威联通 / Unraid Docker）](#3-通用-nas群晖--绿联--威联通--unraid-docker)
- [二、Windows 桌面端连接 NAS（可选，体验更爽）](#二windows-桌面端连接-nas可选体验更爽)
- [三、建库选型与首次扫描](#三建库选型与首次扫描)
- [四、网络代理、刮削器与 FFmpeg 配置（一键傻瓜化）](#四网络代理刮削器与-ffmpeg-配置一键傻瓜化)
  - [1. 网络代理怎么填？](#1-网络代理怎么填)
  - [2. 内置 JavBus 与演员资料源](#2-内置-javbus-与演员资料源)
  - [3. 一键部署 Amane + MetaTube 刮削器（Windows & NAS）](#3-一键部署-amane--metatube-刮削器windows--nas)
  - [4. FFmpeg 自动截图与 GIF](#4-ffmpeg-自动截图与-gif)
- [五、安全备份与卸载重装恢复说明（重要）](#五安全备份与卸载重装恢复说明重要)
- [六、常见问题速查（FAQ）](#六常见问题速查faq)

---

## 快速选型：我该装哪一版？

```text
你的影片平时放在哪里？
├─ 放在电脑硬盘 / 移动硬盘 ──────────▶ 装【Windows 纯电脑单机版】（双击安装包直接用）
└─ 放在家里 NAS（飞牛 / 群晖等） ───▶ NAS 上装【飞牛 FPK 或 Docker Compose】
                                       └─ 想在电脑上用本地播放器极速硬解？
                                          再装一个【Windows 桌面端】连上 NAS 即可！
```

---

## 一、安装与首次启动

### 1. Windows 纯电脑单机版

1. 运行 `Local Media Manager_<版本>_x64-setup.exe` 安装。
   > [!NOTE]
   > 软件已内置 `.NET 8` 运行环境，无需额外配置 .NET。如果 Windows 弹出 SmartScreen 保护拦截，点 **「更多信息 → 仍要运行」** 即可。
2. 首次启动会自动初始化数据目录（`%LOCALAPPDATA%\local.media.manager\数据`）；以后有新版本时**直接覆盖安装新版 `.exe`**，影片资料、评分、标签与设置都会自动保留。
3. **如遇双击无反应或提示缺少 DLL（正常 Win11 一般不需要）**：
   - 安装 **Visual C++ 2015–2022 运行库（x64）**：[`vc_redist.x64.exe`](https://aka.ms/vs/17/release/vc_redist.x64.exe)（[微软官方说明](https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist)）
   - 精简版/老版本 Win10 若缺桌面网页内核，安装 **Edge WebView2 Runtime**：[微软下载页](https://developer.microsoft.com/zh-cn/microsoft-edge/webview2/)

---

### 2. 飞牛 fnOS 原生版（FPK）

> [!IMPORTANT]
> **必须严格按「先导镜像 → 再装 FPK」两步操作**（本安装包不强制依赖从外网拉镜像）：

1. **导入离线镜像包**：
   - 打开飞牛 **「Docker → 本地镜像 → 添加/导入镜像」**，选择 `localmediamanager-images-<版本>.tar`。
   - 导入完成后，确认列表中出现同版本的 `localmediamanager-server`、`localmediamanager-gateway`、`localmediamanager-remote-edge` 三个镜像。
2. **安装 FPK 应用**：
   - 打开飞牛 **「应用中心 → 手动安装」**，上传并安装 `localmediamanager-<版本>.fpk`。
3. **应用内一键授权媒体目录（无需手动重启）**：
   - 打开「本地媒体管理器」，在首页欢迎向导或 **「媒体库 → 新建媒体库 → 授权媒体目录」** 中点击授权按钮。
   - **强烈建议一次性选择你的顶层媒体根文件夹**（例如整个影视总目录或对应存储空间根目录）。
   - 确认后界面会自动等待 **10～20 秒**，后台完成自动挂载后直接就能新建媒体库并浏览里面所有子文件夹，**无需再自己去应用中心点停用→启动**！以后你在该根目录下新建子文件夹也会直接可见。

---

### 3. 通用 NAS（群晖 / 绿联 / 威联通 / Unraid Docker）

1. 复制仓库中的 [deploy/docker/docker-compose.yml](../deploy/docker/docker-compose.yml)，按你 NAS 的真实路径修改挂载：
   ```yaml
   volumes:
     - /volume1/docker/lmm/data:/data         # 数据与数据库目录
     - /volume1/docker/lmm/tls:/certs         # 局域网 HTTPS 证书目录
     - /volume1/movies:/media-roots/movies    # 媒体目录 1（可挂多个）
     - /volume2/videos:/media-roots/videos    # 媒体目录 2
   ```
2. 执行 `docker compose up -d`（离线环境先执行 `docker load -i localmediamanager-images-<版本>.tar`）。
3. 启动后，浏览器打开 **`http://<NAS_IP>:8088`** 即可使用；容器内已自带 FFmpeg。

---

## 二、Windows 桌面端连接 NAS（可选，体验更爽）

如果你想在电脑上直接浏览 NAS 媒体库、一键调用本机 **PotPlayer / VLC / 迅雷影音** 硬解流畅播 NAS 原片：

1. 在电脑端打开 **「设置 → 数据服务器」**，运行模式选 **`Docker / NAS Server`**，服务器地址填写：**`https://<NAS_IP>:47931`**。
2. **首次安装信任证书（仅需一次，有效期 20 年）**：
   - 点击旁边的 **「下载 NAS 证书」**（或浏览器访问 `https://<NAS_IP>:47931/ca.crt`，点高级继续下载 `lmm-local-ca.crt`）。
   - 双击下载好的 `lmm-local-ca.crt` → 点击 **「安装证书」** → 选择 **「将所有的证书都放入下列存储」** → 点击浏览选择 **「受信任的根证书颁发机构」** → 一路确定完成。
3. 回到设置页点击 **「测试连接」并保存** 即可。
   > [!TIP]
   > - 只在浏览器使用网页版或飞牛 App、或者只在纯电脑单机使用时，**不需要安装任何证书**。
   > - 装完一次根证书后有效期 20 年，后续软件升级或路由器换局域网 IP 都不用重装证书。

---

## 三、建库选型与首次扫描

打开 **「媒体库 → 新建媒体库」**，根据文件夹里存放的内容选择最合适的类型：

| 媒体库类型 | 最适合放什么视频？ | 效果与特点 |
|---|---|---|
| **标准影片库** | 有规范番号的电影（如日韩番号、FC2 等） | 自动识别番号，在线刮削标题、简介、海报、背景图、演员与 NFO；支持按番号自动去重、智能整理重命名与资料补全。 |
| **普通媒体库** | 无番号单部散片、自拍、主播 / 网红录像 | 不联网刮削，直接平铺展示在影片墙；支持 FFmpeg 自动截图池、手选电影封面或缩略图，支持标签、收藏与评分。 |
| **文件夹媒体库** | 按人物、主题或系列分文件夹打包的合集 | 按顶层子文件夹折叠成「合集卡」；点进去支持按子目录分季浏览、整套重命名、批量打标、一键换合集封面。 |

- **来源类型怎么选**：电脑插本地硬盘 / NAS 本地磁盘选 **「本地」**；挂载的 SMB / NFS 网盘或移动网络盘务必选 **「远程挂载」**（断网或未挂载时会自动标离线并跳过清理，防误删入库记录）。
- **开始入库**：建库保存后，直接点媒体库页面右上角的 **「增量扫描」**（支持多库一次总扫描，跨库移动文件也能保留原有评分与标签）。

---

## 四、网络代理、刮削器与 FFmpeg 配置（一键傻瓜化）

> [!TIP]
> 在 **「设置 → 插件中心」** 改完任何选项后，记得点右下角 **「保存设置」**，可点 **「检测全部来源」** 确认连通性。

### 1. 网络代理怎么填？

| 使用端 | 推荐设置方式 | 注意事项 |
|---|---|---|
| **Windows 纯电脑单机** | 代理软件开启系统代理后，在 LMM 选 **「系统代理」**；或选 **「手动代理」** 填本地 HTTP 地址（如 `http://127.0.0.1:7890`） | 只填 `http://` 或 `https://`，**不支持 `socks5://`** |
| **NAS 端（飞牛 / Docker）** | 在代理软件里开启 **「允许局域网连接（Allow LAN）」**；在 LMM 选 **「手动代理」**，填 **`http://<代理所在设备局域网IP>:<HTTP端口>`** | 同局域网的 `127.0.0.1`、`192.168.x.x`、`10.x.x.x` 会自动直连，不会被代理误拦截 |

---

### 2. 内置 JavBus 与演员资料源

- **JavBus**：软件已内置直连，默认即可用。如果主域名连不上，点开设置里的 **「批量测通镜像池」** 一键切换到最快的可用域名；遇到人机验证提示时，再按页面说明复制浏览器 Cookie 填入即可。
- **演员资料源**：需要补充演员头像、身高/罩杯等详细档案时，可按需开启 **Minnano / Wikipedia JP**（或在接入 Amane 后优先使用 Amane 缓存）。

---

### 3. 一键部署 Amane + MetaTube 刮削器（Windows & NAS）

**Amane**（多源增强刮削与演员/高画质图补全）与 **MetaTube**（高速备用刮削后端）均作为独立容器运行，**不要放进 LMM 安装目录或 `plugins` 文件夹**——它们与 LMM 主程序完全隔离（LMM 升级或卸载不会丢失它们的配置和数据，平时不用也能按需启停）。

> [!NOTE]
> **关于新版本升级**：LMM 主程序内的「检查更新」目前只检查 LMM 本身的发布版本，不会弹窗提示第三方刮削器升级；但一键部署的 Amane（`ghcr.io/sqzw-x/amane:latest`）与 MetaTube（`ghcr.io/metatube-community/metatube-server:latest`）均跟踪 `:latest` 最新标签，在飞牛 Docker「镜像」页可看到上游新版本提示，也可以直接在 LMM 一键卡片里点击 **「更新镜像」** 一键拉新。

#### 场景 A：Windows 纯电脑端（最傻瓜化）
1. 在电脑上安装并启动 [**Docker Desktop**](https://www.docker.com/products/docker-desktop/)（如已安装但没开，直接在插件中心点 **「一键启动 Docker Desktop」**，软件会自动等待其就绪）。
2. 打开 LMM **「设置 → 插件中心 → 本机 Docker 刮削服务一键部署」**：
   - 默认端口分别为 Amane `18086`、MetaTube `8080`；如本机端口被占用，可直接在该卡片上修改端口。
   - 如需容器走代理，填入本机代理地址（如 `http://127.0.0.1:7890`，软件会自动转换为容器可用的 `http://host.docker.internal:7890`）。
   - 点击 **「一键安装并接入」**，稍候片刻软件会自动创建容器、读取 Amane Token 并等待接口就绪，回填 `http://127.0.0.1:<端口>/` 与 Token 并自动保存接入。
   - 后续随时可在同一张卡片里点击 **启动 / 停止 / 重启 / 更新镜像 / 移除容器**（或导入 `.tar` 离线镜像）。

#### 场景 B：飞牛 fnOS NAS 端（全新一键部署！）
1. 在网页端（或已连上 NAS 的 Windows 桌面端）打开 **「设置 → 插件中心 → 一键部署 NAS 刮削服务（Amane + MetaTube）」**。
2. 默认端口分别为 Amane `18086`、MetaTube `8080`；如需外网代理，填入局域网 HTTP 代理地址（不支持 `socks5://`）。
3. 点击 **「一键部署并接入 NAS 刮削器」**：
   - 后台会在 NAS 独立创建名为 **`lmm-scraper`** 的 Docker Compose 项目（注意：如果你之前自己建过同名容器 `lmm-amane` / `lmm-metatube`，请先删除旧同名容器以免冲突）；
   - 等接口就绪后**自动获取你的 NAS 局域网 IP 与 Amane API Token**，回填 `http://<NAS_IP>:18086/`、`http://<NAS_IP>:8080/` 与 Token 并保存。

#### 场景 C：群晖 / 威联通 / 绿联等通用 NAS 手动 Compose 部署
1. 通用 Docker NAS 在「设置 → 插件中心」可点 **「下载 docker-compose.yml」**（或展开下方完整 YAML 手动新建），在 NAS Docker Compose 新建独立项目 **`lmm-scraper`** 并启动。
2. 启动几秒后，到项目目录下的 **`<项目路径>/scraper-data/amane-data/token`** 查看生成的一串 Token（若改过数据目录前缀 `<自定义>`，路径为 `<项目路径>/<自定义>/amane-data/token`）。
3. 回到 LMM 插件中心展开「Amane 增强同步」和「MetaTube 同步服务」，填入 `http://<NAS_IP>:18086/`、Token 与 `http://<NAS_IP>:8080/`，点 **「测试同步」** 并保存。

<details>
<summary>手动 Docker Compose YAML 参考模板（推荐项目名：<code>lmm-scraper</code>）</summary>

```yaml
name: lmm-scraper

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
      # 如需容器代理，取消下面三行注释并改为实际 HTTP 代理地址（勿填 socks5://）
      # HTTP_PROXY: "http://192.168.1.50:7890"
      # HTTPS_PROXY: "http://192.168.1.50:7890"
      # NO_PROXY: "localhost,127.0.0.1,10.0.0.0/8,172.16.0.0/12,192.168.0.0/16"
    volumes:
      - ./scraper-data/amane-data:/data

  metatube:
    image: ghcr.io/metatube-community/metatube-server:latest
    container_name: lmm-metatube
    restart: unless-stopped
    command: ["-dsn", "/config/metatube.db", "-db-auto-migrate"]
    ports:
      - "8080:8080"
    environment:
      PORT: "8080"
    volumes:
      - ./scraper-data/metatube-data:/config
```

</details>

---

### 4. FFmpeg 自动截图与 GIF

- **NAS Docker / 飞牛版**：镜像已内置 FFmpeg，开箱即用。
- **Windows 纯电脑单机版**：未配置时默认关闭（不影响扫描与刮削）。在 **「设置 → 插件中心 → FFmpeg 截图工具」** 直接点击 **「一键下载并配置 FFmpeg」**（自动按当前设置代理下载官方构建并启用）即可生成截图池、预览图和动态 GIF 封面。

---

## 五、安全备份与卸载重装恢复说明（重要）

很多朋友会问：**“如果我要测试重装或迁移到新设备，只备份软件里的数据库够不够？”**

请先看清楚不同文件的存放位置与作用：

| 数据内容 | 存放位置 / 获取方式 | 是否包含在软件 `.zip` 备份里？ | 丢了有什么影响？ |
|---|---|---|---|
| **数据库 & 软件设置**<br>（影片记录、评分、收藏、标签、播放历史、插件/重命名配置） | 软件内「设置 → 数据与备份 → 创建备份」导出 `.zip`；<br>或位于 `data/LocalMediaManager.db` & `config/` | ✅ **包含** | 丢失全部媒体库、评分、收藏与分类记录 |
| **MediaStorage 图片资源**<br>（已下载海报、封面、演员头像、FFmpeg 截图、GIF） | 位于应用 `data/MediaStorage/`（或你在「设置 → 媒体资源」自定义的独立目录） | ❌ **不包含**（体积通常很大） | 只恢复 `.zip` 后片卡仍在，但封面图需要重新刮削或重新截图 |
| **NAS 20 年私有 CA 证书**<br>（Windows 桌面端信任的 NAS TLS 凭据） | 位于 NAS 应用数据外的 `tls/` 目录 | ❌ **不包含** | 重建 `tls/` 后，Windows 桌面端需重新下载安装一次新证书 |

### 100% 原样无损还原方法

- **飞牛 fnOS 卸载/迁移还原前**：
  1. 先在飞牛应用中心 **停用**「本地媒体管理器」（确保数据库缓存彻底写入磁盘）。
  2. 将 `data/`（含数据库和默认的 `MediaStorage`；如已改到独立目录则该独立目录不受卸载影响）与 `tls/` **整份复制到你自己的安全共享文件夹**。
  3. 还原时：先**停用**应用 → 把备份好的 `data/` 与 `tls/` 原样拷回覆盖（若新安装实例曾提前启动过一次，顺手删掉应用运行目录下的 `run/data-identity` 文件，让服务端自动认领恢复回来的原有数据身份）→ 授权回**和之前完全相同的顶层媒体目录** → **启动**应用。所有影片、评分、海报截图和桌面端信任证书都会 **100% 原样恢复**！
- **Windows 纯电脑版想零风险测试全新空库**：
  - 无需真卸载：先彻底退出软件 → 把 `%LOCALAPPDATA%\local.media.manager\数据` **改名**成 `数据_备份` → 打开软件就是全新的空环境；测完退出删掉临时新文件夹，再把 `数据_备份` 改回 `数据` 即可秒级恢复。
- *(注意：如果你在软件内使用了「上传备份 → 创建恢复计划」还原 `.zip`，重新启动一次本地媒体管理器才会完成替换。)*

---

## 六、常见问题速查（FAQ）

1. **飞牛安装 FPK 提示失败 / `No such image`？**
   > 请先去飞牛 **「Docker → 本地镜像」** 导入与该 FPK **版本号完全一致** 的 `localmediamanager-images-<版本>.tar`，确认 `server`、`remote-edge`、`gateway` 三个镜像都存在后再安装 FPK。
2. **飞牛授权媒体文件夹后还是看不到，要重启应用吗？**
   > **新版无需手动重启应用。** 请尽量直接在软件内点击 **「授权媒体目录」** 并授权顶层媒体根文件夹，界面会自动等待 **10～20 秒**完成容器挂载并直接可用；如果你是在飞牛应用中心设置页面修改权限，也会在约 **10～30 秒内**自动同步生效。
3. **扫描完成后有影片没有海报或信息？**
   > 确认建库类型选的是 **「标准影片库」**（普通媒体库和文件夹媒体库按设计不联网刮削），同时确认 **「设置 → 媒体资源 → 扫描后自动同步」** 已打开，且「设置 → 插件中心」中对应数据源或代理已配置并测试通过。
4. **外网刮削超时、图片裂开？**
   > 检查「设置 → 插件中心 → 来源网络」里的代理地址是否填写正确（仅支持 `http://` / `https://`，不能填 `socks5://`）；NAS 端请务必打开代理软件的 **「允许局域网连接」**。
5. **Windows 桌面端连接 NAS 报 SSL / 证书不信任？**
   > 按 [第二节](#二windows-桌面端连接-nas可选体验更爽) 下载 `lmm-local-ca.crt`，并务必装入 Windows 的 **「受信任的根证书颁发机构」**（装在「个人」或「当前用户自动选择」里可能会无效）。
6. **Amane 启动了，不知道 Token 在哪里找？**
   > 如果在 Windows 或飞牛 NAS 上使用软件内的**一键部署**，系统会自动读取并填入保存，完全不需要手动找 Token；如果是在通用 NAS 上手工用 Compose 启动，Token 在项目目录下的 `scraper-data/amane-data/token` 文件中。
