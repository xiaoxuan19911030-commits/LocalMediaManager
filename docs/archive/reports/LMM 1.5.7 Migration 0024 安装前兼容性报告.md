# LMM 1.5.7 Migration 0024 安装前兼容性报告

## 判定

**BLOCKED_MIGRATION_COMPATIBILITY**

1.5.7 不能安全原地升级带有当前旧 0024 记录的数据库。Migration runner 在任何备份、迁移或数据写入前即因 checksum mismatch 停止。

## mismatch 根因

- 1.5.7 发布 revision：`0275e39209196d29834be7f20d962120a3ba664a`
- 该 revision 中 0024 只创建两个表达式索引，没有写入 `DatabaseMetadata.SchemaVersion`。
- 当前规范化 checksum：`1e9a4ddf3c8d13e876c16bc07aa47055f624e5e80f47bf40d5a36d990cb0c850`。
- 旧测试卷记录：`4195bae9f21a0a72742388ab9f4b56b4eaf80e922a9a4286efb3902351ace89d`。
- 差异来自 `9e2879932d401ba2b07775ed663fa07acb307046`，该提交在 0024 末尾增加了 `SchemaVersion=24` 写入。

## 0024 历史

| 状态 | Commit | 内容/checksum |
|---|---|---|
| 首次加入 | `629ae1a09a631d9557e698b628ab22a3a3a1fa62` | 两个表达式索引；`1e9a4ddf3c8d13e876c16bc07aa47055f624e5e80f47bf40d5a36d990cb0c850` |
| 后续修改 | `9e2879932d401ba2b07775ed663fa07acb307046` | 增加 SchemaVersion=24；`4195bae9f21a0a72742388ab9f4b56b4eaf80e922a9a4286efb3902351ace89d` |
| 1.5.7 发布 | `0275e39209196d29834be7f20d962120a3ba664a` | 使用首次加入内容；`1e9a4ddf3c8d13e876c16bc07aa47055f624e5e80f47bf40d5a36d990cb0c850` |

0024 确实被修改过；1.5.7 当前使用首次加入版本的 checksum。

## 受影响正式版本

`release/1.5.1-performance-validation` 从 `9e287993` 继续演进，后续 1.5.1–1.5.6 的发布/测试构建链属于修改后的 0024 历史。1.5.0 早于 0024 首次加入，不包含该迁移。1.5.7 重新携带未修改内容，因此不能直接升级这些数据库。

## 旧 lmm-test volume（只读）

Volume：`lmm-test_lmm-test-data`

- AppliedVersion：`24`
- Name：`0024_PersonalRecommendationDuplicateIndexes`
- recorded checksum：`4195bae9f21a0a72742388ab9f4b56b4eaf80e922a9a4286efb3902351ace89d`
- `DatabaseMetadata.SchemaVersion`：`24`
- volume 数据库 SHA-256（读取前/读取后）：`A8A2DC42D98BADADB31F68B049C13BA7E1F74375229616F8EC812C8037D4B25E`
- 只读挂载，前后 hash 相同；未删除、修改或重建 volume。

## 已有数据库升级模拟

从旧 volume 只读复制出隔离 fixture，保留完整 SchemaMigrations 和 0024 记录，执行 1.5.7 Migration 程序 `upgrade --confirm`：

- 结果：`InvalidDataException: Migration checksum mismatch: version=24, name=0024_PersonalRecommendationDuplicateIndexes`
- 在检查阶段停止，未创建升级备份，未执行 migration SQL，未重写 checksum，未清理 history，未重建数据库。

## 结论

**BLOCKED_MIGRATION_COMPATIBILITY**

在确认正式 NAS 当前 0024 checksum 并提供兼容的正式 Migration 方案前，禁止安装 1.5.7。未修改 0024、Migration runner、正式数据库或发布产物。
