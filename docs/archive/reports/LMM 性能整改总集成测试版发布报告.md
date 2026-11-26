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

## 2026-10-08 最终本地发布门禁

- 版本：1.5.7
- 完整 Git SHA：0275e39209196d29834be7f20d962120a3ba664a
- Server Image ID：sha256:199b0346ca1005855090337fdc870c4e5aae2e40f2d5bb745b770e33cb7c657c
- Remote Edge Image ID：sha256:356be5b78bbc8b1f8c80539c2344e966804d56a73e16e0144ee38bbe1f7a92f1
- 镜像 tar：`D:\自用软件\源代码目录\本地媒体管理器\artifacts\fnos-release-1.5.7\localmediamanager-images-1.5.7.tar`
- tar SHA-256：D0F93369E39E714E4A9B9B38E780CBE1BF6D064D88D935EE3BE479B3EF53D020
- FPK：`D:\自用软件\源代码目录\本地媒体管理器\artifacts\fnos-release-1.5.7\localmediamanager-1.5.7.fpk`
- FPK SHA-256：8B5660D6F837EE36AB6586A8F71AFF50BD74FB2A108DE54D3499FF4B792F2C08
- 正式默认：`RECOMMENDED_PRODUCTION_MODE = FIXED_1`，Active Movies 默认 1；Adaptive Scheduler 保留但未启用。

### 门禁

- Bridge：672/672 PASS
- Performance Harness：27/27 PASS
- Web typecheck/build：PASS；保留既有 bundle size warning
- Compose config：PASS
- Shell LF：17/17 PASS
- fnOS Controller：44/44 PASS
- fnOS native media authorization regression：PASS（本地真实 Docker 模拟；FNOS_PLATFORM_EVENTS=NOT_TESTED）
- 隔离 lmm-test smoke：PASS；Server healthy、Gateway started、`/health` HTTP 200、migration/databaseAvailable PASS。首次复用旧测试卷出现 0024 checksum mismatch，未修改旧卷；随后使用全新隔离项目/卷通过。
- 两张镜像：linux/amd64，OCI revision 与完整 Git SHA 一致
- FPK：不含 Docker 镜像；tar：仅含 Server 与 Remote Edge

本次只完成本地发布门禁和产物生成。未上传 NAS、未安装 NAS、未进行 NAS 真机性能验收，不能以本报告替代 NAS 验收。