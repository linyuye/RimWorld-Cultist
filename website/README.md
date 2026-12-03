# cultist 网站

`overview/` 部署到 `cultist.yycoding.cc/`，`log/` 部署到 `cultist.yycoding.cc/updates/`。中英百科部署到 `cultist.yycoding.cc/wiki/`。

每次更新在 `updates.json` 新增一条记录，日期与时间按北京时间填写。类别用 `release`、`fix`、`work` 或 `test`。版本可填写 `version`，补充说明可填写 `items` 字符串数组。构建会按日期和时间倒序排列。

```powershell
# 在 cultist 仓库根目录执行，用临时目录保存静态产物
python website/build.py (Join-Path $env:TEMP 'cultist-site')
```

将 overview/ 的内容同步到子域名的文档根目录，将 log/ 的内容同步到根目录下的 updates/。封面由内置 ImageGen 生成，主题为夜雾中的边缘科研殖民地和透出金光的古老石门。
