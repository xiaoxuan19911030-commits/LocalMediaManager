# Amane 第四阶段 NAS 隔离验收记录

## 结论

本阶段未进行 NAS 部署或真机刮削。NAS 网络可达，但没有可用的已授权管理通道，因此按安全边界停止在只读核对阶段。正式 `localmediamanager` 项目、数据库、媒体、MetaTube 和任务队列未被操作。

## 只读核对

- 目标：`192.168.3.17`，SSH `22`，用户 `xuan1991`。
- SSH 使用 `BatchMode=yes`、6 秒连接超时，结果为 `Permission denied (publickey,password)`；没有尝试密码，也没有修改 SSH 配置或账号权限。
- fnOS Web 入口 `http://192.168.3.17/` 与 `http://192.168.3.17:5666/` 返回 fnOS 登录页（HTTP 200）。HTTPS 证书握手未通过。本机没有可复用的登录会话或已授权 fnOS Docker API 凭据。
- 端口探测结果：80、443、5666 可达；LMM 47831、47832 和 Amane 18086 未开放。这些结果只用于判断通道，不代表正式服务健康状态。
- 本机 Docker 仅有 `default` 和 `desktop-linux` 上下文；没有 NAS Docker context。`lmm-delete-nas-isolated-20261016` 不存在于本机 Docker 列表，未启动任何删除隔离项目。
- 本地 Amane 容器 `lmm-amane-probe-20261018` 仍为停止状态；本阶段未重新启动。

## 未执行项目

以下项目均标记为未验证：NAS 隔离 LMM/Amane 创建或复用、固定 Digest 部署、Token 认证、NAS 网络来源对比、MetaTube 回退、NAS 真实同步、演员与图片保存、远端任务取消/超时、NAS SQLite 锁冲突、容器重启持久化及正式发布门禁。

## 安全结论

没有可安全使用的 NAS 管理通道时，不能证明隔离挂载、数据卷、网络和正式项目边界，也不能声称已完成真机验收或具备正式发布条件。恢复 SSH 密钥授权或提供现有 fnOS 管理会话后，才可继续建立独立隔离项目；届时仍需先只读核对正式 Compose、卷和挂载，再执行测试部署。

