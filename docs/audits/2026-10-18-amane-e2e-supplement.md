# Amane 第三阶段补充真实样本验收

## 范围

本次使用第一阶段 8 个可用样本中除 `FC2-PPV-2802445` 外的 7 个样本，在独立 `round2` 数据库、媒体目录和图片目录中，通过 LMM `/api/videos/{id}/sync?source=Amane` 实际执行同步。Amane 使用既有本地隔离容器和数据卷；正式 NAS、正式数据库、正式媒体及正式图片未连接。

## 逐样本结果

| 番号 | 元数据保存 | 演员关联 | Poster | Fanart/Thumb | 影片墙 | 结论 |
| --- | --- | --- | --- | --- | --- | --- |
| FC2-PPV-1186761 | 完成；日期、标题、简介写入 | 原始未返回演员 | Poster 成功 | Thumb 成功；未返回 Fanart | 卡片和封面 URL 正常 | 通过，资料本身无演员/背景图 |
| FC2-PPV-1262472 | 完成；原始未提供发行日期，保持空值 | 原始未返回演员 | Poster 成功 | Thumb 成功；未返回 Fanart | 卡片和封面 URL 正常 | 通过，缺失日期来自来源 |
| ABP-583 | 完成 | `愛音まりあ` 关联成功并复用已有演员 | Amane 同源 Poster 成功 | JavBus Thumb HTTP 403；未返回 Fanart | 卡片和封面 URL 正常 | 警告完成；上游缩略图受限 |
| 259LUXU-427 | 完成 | 原始未返回演员 | Poster 成功 | Thumb 成功；未返回 Fanart | 卡片和封面 URL 正常 | 通过 |
| 259LUXU-714 | 完成 | 原始未返回演员 | Poster 成功 | Thumb 成功；未返回 Fanart | 卡片和封面 URL 正常 | 通过 |
| EBOD-318 | 完成 | `本田岬` 新关联成功 | Poster 成功 | JavBus Thumb HTTP 403；未返回 Fanart | 卡片和封面 URL 正常 | 警告完成；上游缩略图受限 |
| 420MGMR-131 | 完成 | 原始未返回演员 | Poster 成功 | Thumb 成功；未返回 Fanart | 卡片和封面 URL 正常 | 通过 |

Amane 返回的 `poster_urls` 被保存为 Poster，`thumb_urls` 被保存为 LMM Thumbnail。此次 7 个响应都没有可保存的 Fanart 字段；不能把 Thumb 计为 Fanart。

## 保护与生命周期验证

- `IPX-991` 额外作为保护样本同步两次。手工标题、简介、收藏、4.5 评分、播放次数 7、自定义标签和锁定 User Poster 均保持不变；Amane Poster 作为独立未锁定 Provider 资源保存，未覆盖锁定文件。
- 两次连续同步请求只创建一个活动任务：第二次返回原任务 `53`，`created=false`；任务最终完成。
- 7 个新增任务全部真实完成：5 个 `Completed`，2 个 `CompletedWithWarnings`（仅 JavBus Thumb 403）。没有无结果或异常重试。
- 影片墙卡片读取到 7/7 的标题、番号、日期（来源有日期时）和封面 URL；保护样本显示收藏和评分。

## 证据与限制

- 隔离数据库、图片和诊断证据：`.codex-temp/amane-e2e-20261018/round2/`。
- Amane 结果来源快照：`artifacts/amane-feasibility-20261018/sample-results.json`；本轮数据库核验记录：`.codex-temp/amane-e2e-20261018/round2/verification.json`。
- 定向自动化回归：AmaneApiClient/ProviderEngine 共 92/92 通过；Bridge Debug 构建 0 警告、0 错误。
- 本次没有修改产品代码。JavBus 403、来源缺少演员/日期/Fanart 属于本机网络或上游返回限制，未将其伪报为 LMM 保存缺陷。NAS 隔离验收仍未进行。

