export function nodeLabel(node, fallback = '--') {
  if (!node) return fallback
  const code = String(node.code ?? '').trim()
  const name = String(node.name ?? '').trim()
  if (!name) return code || fallback
  return code && !name.startsWith(code) ? `${code} · ${name}` : name
}
