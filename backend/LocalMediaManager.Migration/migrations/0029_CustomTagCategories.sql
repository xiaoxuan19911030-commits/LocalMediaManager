CREATE TABLE IF NOT EXISTS TagCategories (
    Id INTEGER PRIMARY KEY AUTOINCREMENT,
    Name TEXT NOT NULL,
    NormalizedName TEXT NOT NULL COLLATE NOCASE UNIQUE,
    SortOrder INTEGER NOT NULL DEFAULT 0,
    IsSystem INTEGER NOT NULL DEFAULT 0,
    CreatedAt TEXT NOT NULL,
    UpdatedAt TEXT NOT NULL
);

ALTER TABLE Tags ADD COLUMN CategoryId INTEGER REFERENCES TagCategories(Id) ON DELETE SET NULL;
CREATE INDEX IF NOT EXISTS IX_Tags_CategoryId ON Tags(CategoryId);

CREATE TABLE IF NOT EXISTS TagSortCache (
    TagId INTEGER PRIMARY KEY REFERENCES Tags(Id) ON DELETE CASCADE,
    MovieCount INTEGER NOT NULL,
    SortDate TEXT NOT NULL
);

INSERT OR IGNORE INTO TagCategories(Name,NormalizedName,SortOrder,IsSystem,CreatedAt,UpdatedAt) VALUES
 ('评分','评分',0,1,datetime('now'),datetime('now')),
 ('身材 / 特征','身材 / 特征',1,0,datetime('now'),datetime('now')),
 ('服装','服装',2,0,datetime('now'),datetime('now')),
 ('8888','8888',3,0,datetime('now'),datetime('now')),
 ('骑兵 / 步兵','骑兵 / 步兵',4,0,datetime('now'),datetime('now')),
 ('行为','行为',5,0,datetime('now'),datetime('now')),
 ('其他','其他',6,0,datetime('now'),datetime('now'));

INSERT OR IGNORE INTO Tags(Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt)
SELECT value, value, 'User', (SELECT Id FROM TagCategories WHERE Name='评分'), datetime('now'), datetime('now')
FROM (SELECT '五星' AS value UNION ALL SELECT '四星' UNION ALL SELECT '三星' UNION ALL SELECT '二星' UNION ALL SELECT '一星');

UPDATE Tags SET CategoryId=(SELECT Id FROM TagCategories WHERE Name='评分')
 WHERE Name IN ('五星','四星','三星','二星','一星');
UPDATE Tags SET CategoryId=(SELECT Id FROM TagCategories WHERE Name='身材 / 特征')
 WHERE Name IN ('高颜值','好身材大长腿','娇小可爱清纯','白虎','大屌','外国','国产','不露脸');
UPDATE Tags SET CategoryId=(SELECT Id FROM TagCategories WHERE Name='服装')
 WHERE Name IN ('制服丝袜','制服','丝袜','紧身裤');
UPDATE Tags SET CategoryId=(SELECT Id FROM TagCategories WHERE Name='骑兵 / 步兵')
 WHERE Name IN ('无码','有码');
UPDATE Tags SET CategoryId=(SELECT Id FROM TagCategories WHERE Name='行为')
 WHERE Name IN ('强制','按摩','持续输出','BCBCBC','多人','剧情','爆操');
UPDATE Tags SET CategoryId=(SELECT Id FROM TagCategories WHERE Name='其他')
    WHERE Source IN ('User','LegacyLabel') AND CategoryId IS NULL
   AND Name NOT IN ('已收藏','我的收藏','新加入');

INSERT OR IGNORE INTO MovieTags(MovieId,TagId,CreatedAt)
SELECT s.MovieId,t.Id,datetime('now') FROM UserMovieState s JOIN Tags t
  ON t.Name=CASE CAST(ROUND(s.UserRating) AS INTEGER) WHEN 5 THEN '五星' WHEN 4 THEN '四星' WHEN 3 THEN '三星' WHEN 2 THEN '二星' WHEN 1 THEN '一星' END
WHERE s.HasUserRating=1 AND s.UserRating BETWEEN 0.5 AND 5;

UPDATE UserMovieState SET UserRating=ROUND(UserRating)
 WHERE HasUserRating=1 AND UserRating BETWEEN 0.5 AND 5 AND UserRating<>ROUND(UserRating);

DELETE FROM MovieTags
 WHERE TagId IN (SELECT Id FROM Tags WHERE Name IN ('五星','四星','三星','二星','一星'))
   AND MovieId IN (SELECT MovieId FROM UserMovieState WHERE HasUserRating=1 AND UserRating BETWEEN 1 AND 5);

INSERT OR IGNORE INTO MovieTags(MovieId,TagId,CreatedAt)
SELECT s.MovieId,t.Id,datetime('now') FROM UserMovieState s JOIN Tags t
  ON t.Name=CASE CAST(s.UserRating AS INTEGER) WHEN 5 THEN '五星' WHEN 4 THEN '四星' WHEN 3 THEN '三星' WHEN 2 THEN '二星' WHEN 1 THEN '一星' END
WHERE s.HasUserRating=1 AND s.UserRating BETWEEN 1 AND 5;
