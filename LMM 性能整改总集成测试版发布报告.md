# LMM 性能整改总集成测试版发布报告

日期：2026-10-08
状态：**BLOCKED — 未生成 FPK/tar**

## 阻塞原因

1. Docker Desktop Linux 引擎不可用：`npipe:////./pipe/dockerDesktopLinuxEngine` 无法连接；启动 Docker Desktop 后仍无 Server API。
2. 正式产物必须从同一完整 Git revision 构建，但当前工作树存在大量未提交 Phase B-F 代码和产物改动；当前 HEAD 为 `7fcf03be548b062b723f94fc95438dd9562c46ff`，不能把 dirty working tree 伪装成完整发布 revision。
3. Python 解释器不可用，fnOS controller/shell Python 门禁未执行。
4. 当前 Compose 仍引用版本 1.4.5；按已存在 FPK 检查，1.4.6 已占用，下一未占用版本候选为 1.4.7，但在发布门禁解除前未修改 VERSION 或同步文件。

## 已完成的无 Docker 验证

- Bridge 全量：672/672 PASS
- Performance Harness 全量：27/27 PASS
- Web typecheck/build：PASS；仅有既有 bundle size warning
- Compose config：PASS
- MetadataSync/Image/NFO/TaskLog/BackgroundBuffer 定向测试：已包含在 Bridge 全量通过
- 未访问 NAS、正式数据库、用户媒体或配置

## 未完成

- Remote Edge 构建
- Server/Remote Edge linux/amd64 镜像构建
- lmm-test 隔离 Docker Smoke
- 同 revision OCI revision 校验
- 合并镜像 tar
- FPK 构建、解包、权限和 payload preflight
- FPK/tar SHA-256、Server Image ID、Remote Edge Image ID
- Python fnOS controller 与 shell LF 门禁

## 默认策略

- `RECOMMENDED_PRODUCTION_MODE = FIXED_1`
- 正式 Active Movies 默认保持 1
- Adaptive Scheduler 保留，但不启用 ADAPTIVE_1_2_4
- 最大档位不超过 4

## 结论

本轮只完成了不依赖 Docker 的构建前验证，未达到正式本地发布门禁；没有生成或交付 FPK/tar，也没有上传、安装或连接 NAS。待 Docker Linux 引擎、Python 解释器和可提交的统一 Git revision 准备好后，才能继续发布步骤。
