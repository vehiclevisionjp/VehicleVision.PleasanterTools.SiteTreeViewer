// スナップショットのテスト用データ（架空の名前だけ）。
export const perm = (over = {}) => ({ principalType: 'user', principalId: 2, principalName: '田中 太郎', loginId: 'tanaka', status: 'active', permissionType: 31, permissions: ['Read', 'Create', 'Update', 'Delete', 'SendMail'], pattern: '読み書き', ...over });
export const site = (over = {}) => ({
  siteId: 1, title: '営業部門', siteType: 'Sites', path: ['営業部門'], depth: 0, parentSiteId: 0, parentTitle: null, parentRelation: 'top',
  inheritance: { state: 'own', fromSiteId: 1, fromTitle: '営業部門' }, permissions: [perm()], ...over,
});
export const inherited = (id, from, fromTitle = '営業部門') => ({ state: 'inherited', fromSiteId: from, fromTitle });
export const snapshot = (sites, over = {}) => ({
  schema: { name: 'sitetreeviewer.sites', version: 2 }, exportedAt: '2026-12-16T10:00:00+09:00', tenantId: 1,
  scope: { kind: 'all', label: 'すべてのサイト', rootSiteId: null, siteCount: sites.length }, sites, ...over,
});
