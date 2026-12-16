# Cultist Wiki

使用 Astro Starlight 生成静态站点，Pagefind 提供中英文搜索。正式版入口为 https://cultist.yycoding.cc/wiki/ 和 https://cultist.yycoding.cc/wiki/en/ 。开发预览可单独部署在同一子域名的 `/wiki/next/` 下。

当前正式版数据来自 v0.10.0 的游戏 XML 和中英语言文件。每种语言有 406 个条目和 16 个指南、目录及首页。原版与译本分别收录，实际游戏按札记去重。改动数据时从 Mod 根目录重新导入。预览模式没有版本标签要求，正式版模式校验干净工作区和版本标签。

```powershell
# 在 website/wiki 目录运行。所需环境为 Node.js、npm、Python 3.10 或更高版本
npm ci
npm run build
python -X utf8 scripts/check-build.py
npm run preview -- --host 127.0.0.1 --port 4321
```

要从开发中的 Mod 刷新数据，可运行 `python -X utf8 scripts/import-release.py ../.. --preview`。构建与正式版并存的开发预览时，设置独立的基路径。输出在 `dist`，发布时仅使用其内容。

```powershell
$env:CULTIST_WIKI_BASE = '/wiki/next'
npm run build
python -X utf8 scripts/check-build.py --base /wiki/next
Remove-Item Env:CULTIST_WIKI_BASE
```

正式版导入示例

```powershell
# checkout 指向已打 v0.10.0 标签的干净 Mod 仓库
python -X utf8 scripts/import-release.py 'C:\path\to\Cultist-v0.10.0'
```

- 手写指南位于 `src/content/docs` 和 `src/content/docs/en`，自动生成的条目位于各语言的 `entries`。
- `src/components/DreamEntry.astro` 渲染藏书、影响和画作。`ReferenceEntry.astro` 渲染其他条目。`MansusMap.astro` 使用游戏的归一化坐标。`RegionDrops.astro` 按卡池权重和三次独立抽取计算概率。
- `scripts/check-build.py` 检查站内路径、锚点、图片、语言对应、条目覆盖和搜索产物。正式上线前再用浏览器验证书架筛选与两种语言的检索。
