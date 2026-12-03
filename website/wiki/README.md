# Cultist Wiki

本站用 Astro Starlight 生成，入口为 /wiki/，英文入口为 /wiki/en/。预览使用已构建的静态产物，可以检查 Pagefind 搜索。

```powershell
# 在 website/wiki 目录运行
npm ci
npm run build
npm run preview -- --host 127.0.0.1 --port 4321
```

首版数据来自 Cultist v0.9.7 发布提交 17502d70ea9382dca65557fe81600144db47efac。导航与攻略维护在 src/content/docs，九相、仪式、灵体、漫宿、物品、追随者和印记的数据来自该版本的 XML 和本地化文件。src/content/docs 下的 entries/ 是生成的条目，条目模板在 src/components/ReferenceEntry.astro。

```powershell
# 用干净的 v0.9.7 Git 检出重新导入参考数据和图片
python scripts/import-release.py 'C:\path\to\Cultist-v0.9.7'
```

静态产物位于 dist。正式部署时将其内容放在cultist.yycoding.cc 的 wiki/ 目录。
