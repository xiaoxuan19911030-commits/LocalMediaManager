# 已完成基线保护清单

## fnOS 授权媒体目录映射

- 状态：已实现并通过隔离专项回归；真机结果须在用户手动安装后单独验收。
- 保护范围：fnOS 实际授权媒体目录必须映射为 `/media:ro`；未授权允许应用启动但必须明确未授权，不得创建应用自身 media 目录的假回退挂载。
- 允许修改条件：涉及 `TRIM_DATA_ACCESSIBLE_PATHS`、`/media`、fnOS 授权及 Compose media volume 必须明确授权；保留用户数据与其他受保护模块。
- 回归要求：执行 FNOS_RUNBOOK.md 定义的 `fnOS media authorization regression` 六类场景，核验实际 Source、Destination、ReadOnly 与 API；失败或证据缺失禁止发布。
- 关联记录：CHANGE_LOG.md「FNOS-MEDIA-AUTH-FALLBACK」。

- 持久化来源：lifecycle 在有 `TRIM_API_TOKEN` 时通过 fnOS 官方
  `trim.file.getSharedAccessibleFolders` 读取共享授权并更新应用 run 缓存；后续启动不得仅
  依赖一次性 `TRIM_DATA_ACCESSIBLE_PATHS` 环境变量。API 空结果不得产生任何 `/media` 回退挂载。

## fnOS Web 媒体目录选择分流

- 状态：已恢复，长期保护
- 保护范围：已授权且 `/media` 可访问时，媒体库“选择媒体文件夹”必须打开 LMM 深色 `MediaDirectoryBrowser`，以 `/media` 为根浏览、展开和选择子目录；不得调用 fnOS 白色系统授权选择器。仅后端明确报告未授权或未挂载时，才可调用 `trim.pickSharedFile()` 完成授权恢复。
- 允许修改条件：仅为明确的媒体目录选择回归修复，并保持 fnOS 授权路径 → `/media:ro`、数据库和媒体数据不变。
- 回归要求：未授权显示白色系统授权界面；已授权显示黑色 LMM 选择器；子目录可展开、选择并应用；重启、升级、Compose 重建后分流保持不变；非授权类网络/代理错误不得伪装成未授权。
- 关联记录：CHANGE_LOG.md「FNOS-MEDIA-PICKER-ROUTING」。

## Remote Edge TLS 持久凭据保护

- 状态：用户明确要求，长期保护。
- 保护范围：TLS 持久目录、Edge 证书和私钥及对应 CA 备份；卸载、重装、升级或运行层重建不得将其作为临时数据删除。
- 允许修改条件：用户明确授权证书恢复或轮换；优先恢复原凭据，私钥不进入源码、Git、FPK、镜像或日志。
- 回归要求：证书/私钥匹配、SAN 与访问地址一致、有效期和客户端 CA 信任正确；本机验证不代替 NAS 启动验收。
- 关联记录：CHANGE_LOG.md「REMOTE-EDGE-TLS-MISSING」。

本文件用于保护用户已经确认正常或已经验收的功能。登记在此处的功能默认冻结：未经用户明确授权，不得修改其行为、数据流程、页面结构、交互、样式或相关依赖。发现疑似问题时先记录证据并请求授权，不得顺手修复或重构。

## 使用规则

- 只有用户明确确认完成或验收后，才能新增基线条目。
- 修改前必须检查本文件；任务范围未明确包含已锁定区域时，视为禁止修改。
- 新需求若确实需要触碰已锁定区域，必须说明原因、影响和回退方式，重新取得用户明确授权。
- 修改后必须验证新功能和基线条目中的原有行为；验证失败时停止部署并报告。
- 本文件只记录长期保护边界，不记录临时版本号、Commit、测试输出或某次运行结果。

## 基线条目模板

```markdown
## <功能或模块>

- 状态：已完成 / 已验收 / 暂时冻结
- 保护范围：<不可随意改变的行为、数据和交互>
- 允许修改条件：<必须满足的业务原因和用户授权>
- 回归要求：<修改后必须验证的原有功能>
- 关联记录：<CHANGE_LOG.md 中的问题或更新标识>
```

## 通用保护边界

以下内容只要被用户确认完成，就自动适用本文件的保护规则：

- 用户数据及其保存、迁移和恢复流程；
- 已验收的页面、导航、详情、播放和返回流程；
- 已验收的影片墙、设置、任务和搜索交互；
- 已验收的 Desktop、Web、Bridge、Docker、fnOS 和发布部署流程。

## Remote 未认证恢复入口

- 状态：已完成，长期保护
- 保护范围：Remote 未认证、凭据丢失或服务暂时不可达时，Windows 设置页必须仍显示运行模式、Remote 地址、切换 Local 和重新配对入口；不得用认证失败遮蔽恢复操作。
- 允许修改条件：仅为明确的可恢复性问题，并保持现有 Device Auth、DPAPI、Access/Refresh 和 Remote Edge 协议不变。
- 回归要求：缺失凭据时设置页可打开、可切 Local、可修改地址、可重新配对；配对成功后凭据恢复且 Remote 立即可用。
- 关联记录：CHANGE_LOG.md「Remote 未认证阻断 Windows 设置恢复入口」

## fnOS 手动镜像导入与 FPK 升级流程

- 状态：用户确认，长期保护
- 保护范围：fnOS 正式发布同时交付合并镜像 tar 与 FPK；Codex 只负责构建、校验和交付产物，不自动操作 fnOS 上传。用户先手动导入镜像 tar，再手动上传 FPK 原地升级；FPK 不内置镜像，lifecycle 不执行 `docker load`，GHCR 不是安装前置条件。
- 允许修改条件：仅在用户明确要求变更 fnOS 正式发布方式，并重新确认镜像分发、数据保护和失败边界后。
- 回归要求：Server/Remote Edge tag 与完整 revision 一致；合并 tar/FPK SHA-256、Image ID 和门禁结果可核验；安装流程不修改 `/data`、`/media`、数据库或用户数据。
- 关联记录：CHANGE_LOG.md「fnOS 正式发布改为手动导入合并镜像 tar」
