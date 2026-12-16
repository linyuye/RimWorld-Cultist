import data from '../data/release.json';

export type Language = 'zh' | 'en';
type Label = Record<Language, string>;
type Region = typeof data.pools[number];
type Book = typeof data.books[number];

export const singleChance = (hits: number, total: number) => hits / total;
export const tripleChance = (hits: number, total: number) => 1 - (1 - hits / total) ** 3;
export const percent = (ratio: number) => Number((ratio * 100).toFixed(1)) + '%';
export const byId = {
  books: new Map(data.books.map(book => [book.id, book])),
  paintings: new Map(data.paintings.map(painting => [painting.id, painting])),
  influences: new Map(data.influences.map(card => [card.id, card])),
};
export const cardId = (aspect: string, strength: number) =>
  aspect === 'SecretHistories' ? 'fleeting' : aspect.toLowerCase() + '-' + strength;

export function atlas(lang: Language) {
  const zh = lang === 'zh';
  const base = import.meta.env.BASE_URL.replace(/\/$/, '');
  const tr = (cn: string, en: string) => zh ? cn : en;
  const local = (row: Label) => row[lang];
  const url = (slug: string) => base + (zh ? '' : '/en') + '/' + slug + '/';
  const entry = (kind: string, id: string) => url('entries/' + kind + '/' + id);
  const image = (row: { image: string }) => base + '/' + row.image;
  const language = (key: string | null) => key
    ? local(data.languages[key as keyof typeof data.languages]) : tr('无古语要求', 'No language required');
  const aspect = (key: string) => local(data.societies.find(s => s.aspect.id === key)!.aspect);
  const tier = (n: number) => tr(n + ' 阶', 'Tier ' + n);
  const cardTitle = (id: string) => {
    const card = byId.influences.get(id)!;
    return local(card.name) + (card.aspect ? ' · ' + aspect(card.aspect) + ' ' + card.strength : '');
  };
  const reading = (book: Book) => {
    if (book.teaches) return tr('学会', 'Learn ') + language(book.teaches);
    if (book.skill) return (book.skill === 'Artistic' ? tr('艺术', 'Artistic') : tr('智识', 'Intellectual')) + ' +' + book.xp;
    return book.aspects.map(aspect).join(' / ') + ' · ' + tier(book.tier);
  };
  const bookTitle = (book: Book) => local(book.name) + (book.requires ? ' · ' + language(book.requires) : '');
  const regionName = (pool: Region) => local(data.gates[pool.gate]) + ' · ' + local(pool.name);
  const version = data.version + (data.preview ? tr(' 开发预览', ' preview') : '');
  return { lang, zh, base, tr, local, url, entry, image, language, aspect, tier, cardTitle, reading, bookTitle, regionName, version };
}
