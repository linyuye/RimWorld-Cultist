import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';

const pages = [
  ['start', '新手指南', 'Getting started'],
  ['mansus', '漫宿与危机', 'The Mansus & crises'],
  ['societies', '九相教会', 'The nine societies'],
  ['rites', '仪式与召唤', 'Rites & summons'],
  ['exploration', '遗迹、拍卖与访客', 'Ruins, auctions & visitors'],
  ['faq', '常见问题', 'FAQ'],
];

const reference = [
  ['index-of-entries', '百科索引', 'Encyclopedia'],
  ['items', '物品图鉴', 'Item catalogue'],
  ['followers', '具名追随者', 'Named followers'],
  ['marks', '主线任务', 'Campaign quests'],
];

const sidebarItems = (pages) => pages.map(([slug, label, en]) => ({ slug, label, translations: { en } }));

export default defineConfig({
  site: 'https://cultist.yycoding.cc',
  base: '/wiki',
  trailingSlash: 'always',
  integrations: [
    starlight({
      title: { 'zh-CN': 'Cultist 百科', en: 'Cultist Wiki' },
      defaultLocale: 'root',
      locales: {
        root: { label: '简体中文', lang: 'zh-CN' },
        en: { label: 'English', lang: 'en' },
      },
      favicon: '/favicon.svg',
      social: [{ icon: 'github', label: 'GitHub', href: 'https://github.com/linyuye/RimWorld-Cultist' }],
      sidebar: [
        { label: '玩法指南', translations: { en: 'Guides' }, items: sidebarItems(pages) },
        { label: '百科图鉴', translations: { en: 'Encyclopedia' }, items: sidebarItems(reference) },
      ],
      customCss: ['./src/styles/wiki.css'],
    }),
  ],
});
