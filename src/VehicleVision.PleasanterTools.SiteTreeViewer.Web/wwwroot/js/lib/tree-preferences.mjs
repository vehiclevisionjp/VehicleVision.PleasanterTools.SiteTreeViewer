// ツリーの表示設定は、このブラウザ内でテナントごとに保存する。
export function treePreferences(tenantId, getStorage = () => globalThis.localStorage) {
  const prefix = `vv-sitetreeviewer-tree-layout:${tenantId ?? 'default'}:`;
  const read = (key) => {
    try {
      return JSON.parse(getStorage().getItem(prefix + key));
    } catch {
      return null;
    }
  };
  const write = (key, value) => {
    try {
      getStorage().setItem(prefix + key, JSON.stringify(value));
    } catch {
      // 保存できない場合も、表示中のツリーはそのまま使える。
    }
  };
  const readPositions = (direction) => {
    const entries = read(direction);
    return new Map(Array.isArray(entries) ? entries.filter((entry) =>
      Array.isArray(entry) && Number.isInteger(entry[0]) &&
      Number.isFinite(entry[1]?.x) && Number.isFinite(entry[1]?.y)) : []);
  };
  return {
    readDirection: () => read('direction') === 'right' ? 'right' : 'down',
    saveDirection: (direction) => write('direction', direction),
    readPositions,
    savePosition(direction, id, position) {
      // 別のタブで動かしたカードも、同じ方向の保存内容に残す。
      const positions = readPositions(direction);
      positions.set(id, position);
      write(direction, [...positions]);
    },
    resetPositions: (direction) => write(direction, []),
  };
}
