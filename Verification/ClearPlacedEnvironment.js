const fs = require('fs');
const path = require('path');

const scenePath = path.resolve('Assets/Scenes/ExplorationBlockout.unity');
const source = fs.readFileSync(scenePath, 'utf8');
const headers = [...source.matchAll(/^--- !u!(\d+) &(\d+)(?: [^\r\n]+)?\r?\n/gm)];
if (headers.length === 0) throw new Error('Unity scene YAML headers were not found.');
const prefix = source.slice(0, headers[0].index);
const docs = headers.map((header, index) => {
  const raw = source.slice(header.index, index + 1 < headers.length
    ? headers[index + 1].index : source.length);
  return { id: header[2], type: Number(header[1]), raw };
});
const byId = new Map(docs.map(doc => [doc.id, doc]));
const roots = docs.filter(doc => doc.type === 1 &&
  /^  m_Name: 07 Low Poly Environment\r?$/m.test(doc.raw));
if (roots.length !== 1) throw new Error(`Expected one placed environment root, found ${roots.length}.`);

const removed = new Set([roots[0].id]);
const ref = (raw, field) => {
  const match = raw.match(new RegExp(`^\\s+${field}: \\{fileID: (\\d+)\\}`, 'm'));
  return match?.[1] ?? null;
};
let changed = true;
while (changed) {
  changed = false;
  for (const doc of docs) {
    if (removed.has(doc.id)) continue;
    const gameObject = ref(doc.raw, 'm_GameObject');
    const father = ref(doc.raw, 'm_Father');
    const parent = ref(doc.raw, 'm_TransformParent');
    const prefab = ref(doc.raw, 'm_PrefabInstance');
    const components = doc.type === 1
      ? [...doc.raw.matchAll(/^  - component: \{fileID: (\d+)\}/gm)].map(match => match[1])
      : [];
    if ((gameObject && removed.has(gameObject)) ||
      (father && removed.has(father)) ||
      (parent && removed.has(parent)) ||
      (prefab && removed.has(prefab)) ||
      components.some(id => removed.has(id))) {
      removed.add(doc.id);
      changed = true;
    }
  }
}

const rootTransform = [...removed].find(id => {
  const doc = byId.get(id);
  return doc?.type === 4 && ref(doc.raw, 'm_GameObject') === roots[0].id;
});
if (!rootTransform) throw new Error('Placed environment transform was not found.');
const childReference = new RegExp(`^  - \\{fileID: ${rootTransform}\\}\\r?\\n`, 'gm');
let detached = 0;
const survivors = docs.filter(doc => !removed.has(doc.id)).map(doc => {
  const raw = doc.raw.replace(childReference, () => { detached++; return ''; });
  return { ...doc, raw };
});
if (detached !== 1) throw new Error(`Expected one parent link, found ${detached}.`);
for (const doc of survivors) {
  for (const match of doc.raw.matchAll(/fileID: (\d+)/g)) {
    if (removed.has(match[1]))
      throw new Error(`Dangling local reference to ${match[1]} in document ${doc.id}.`);
  }
}
const counts = {};
for (const id of removed) {
  const type = byId.get(id)?.type;
  counts[type] = (counts[type] ?? 0) + 1;
}
console.log(JSON.stringify({ scene: scenePath, removedDocuments: removed.size,
  removedByUnityType: counts, remainingDocuments: survivors.length,
  remainingPlacedRoot: survivors.some(doc => doc.raw.includes('m_Name: 07 Low Poly Environment')) }, null, 2));

if (process.argv.includes('--apply')) {
  const backupDir = path.resolve('Backups');
  fs.mkdirSync(backupDir, { recursive: true });
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const backupPath = path.join(backupDir,
    `ExplorationBlockout.before-clear-environment-${stamp}.unity`);
  fs.copyFileSync(scenePath, backupPath);
  fs.writeFileSync(scenePath, prefix + survivors.map(doc => doc.raw).join(''), 'utf8');
  console.log(`Backup: ${backupPath}`);
}
