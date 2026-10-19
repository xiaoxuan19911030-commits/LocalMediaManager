# Amane 独立测试服务（fnOS）

此目录仅启动 Amane，不连接 LMM、正式数据库或媒体目录。镜像固定为官方 Amane 0.22.0 多架构镜像 Digest；`./data` 是本项目专用的持久化 Docker bind volume，独立保存 Token、数据库、配置及刮削资源。Amane 会原子替换 `data/config.toml`，因此整个数据目录以可写目录挂载，避免单文件挂载妨碍设置保存。请保留该目录以保留测试数据。

## 部署前只需确认

在 fnOS Docker 的端口/容器列表确认主机 TCP `18086` 未被占用。历史探测曾显示该端口未开放，但不代表现在仍空闲。若已占用，先暂停并确定一个空闲端口，再只把 Compose 的 `18086:8000` 左侧数字换成该端口；不要改右侧 `8000`。NAS 架构尚未从管理通道核实；该固定镜像支持 `linux/amd64` 和 `linux/arm64`，请在 Docker 的设备/系统信息中确认属于其中之一。

## fnOS Docker 操作

1. 将整个 `amane-fnos-test` 文件夹放到 NAS 上一个独立目录。不要放进正式 LMM 项目目录。
2. 打开 fnOS「Docker」→「项目」→「新建项目」，项目名称填 `amane-isolated-test`，选择此目录中的 `docker-compose.yml`（或选择该目录，按页面提示导入 Compose）。
3. 点击创建/启动。首次启动需要 NAS 能访问 `ghcr.io` 下载固定镜像。
4. 等容器运行后，在 Docker「容器」中打开项目创建的 `amane` 容器，进入「终端」，运行 `cat /data/token`。将输出的 Token 仅保存到本地密码管理器；不要贴到聊天、普通日志或诊断文件。之后 LMM 测试配置使用 `http://<NAS局域网地址>:18086/` 和该 Token。
5. 浏览器可打开 `http://<NAS局域网地址>:18086/`。健康接口为 `/api/health`；受保护 API 使用上述 Token。

默认自动生成 API Token 并持久化在独立 `/data/token`；不要设置 `AMANE_TOKEN=off`。独立数据目录不挂载任何正式媒体、图片或数据库目录。初始配置关闭 LLM 翻译、图片超分和自动演员抓取，下载资源仅含 Poster 与 Thumb，worker 并发为 2。

## 尚待现场确认

- NAS 当前 CPU 架构及 `18086` 端口占用情况无法从本地验证。
- 这是部署准备和本地配置校验，不代表已在 NAS 启动或完成真机刮削验收。
