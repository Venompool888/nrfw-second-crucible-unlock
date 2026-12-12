// Inspect weights in the exported player graph, keeping additive layers separate.
// Piecewise-linear interpolation here is a studio convention, not a runtime trace.
import { readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

export function sampleMovement(graph, parameters) {
  const mix = new Map();
  function visit(id, layer, gain, stack) {
    if (!gain) return;
    const node = graph[id];
    if (!node || stack.has(id)) throw new Error('移动图包含断链或环');
    if (node.clip) {
      const weights = mix.get(layer) ?? new Map();
      weights.set(node.clip, (weights.get(node.clip) ?? 0) + gain);
      mix.set(layer, weights);
      return;
    }
    const parents = new Set(stack).add(id);
    if (!node.x) {
      node.inputs.forEach(({node: target}, i) => visit(target, i ? layer + '.' + i : layer, gain, parents));
      return;
    }
    if (node.y) throw new Error('未支持双轴节点 ' + node.name);
    const value = parameters[node.x] ?? 0;
    if (!Number.isFinite(value)) throw new Error('参数应为数值 ' + node.x);
    const keys = [...node.inputs].sort((a,b) => a.at[0] - b.at[0]);
    const upper = keys.findIndex(k => k.at[0] >= value);
    if (upper <= 0) return visit(keys.at(upper).node, layer, gain, parents);
    const prev = keys[upper - 1], next = keys[upper];
    const t = (value - prev.at[0]) / (next.at[0] - prev.at[0]);
    visit(prev.node, layer, gain * (1 - t), parents);
    visit(next.node, layer, gain * t, parents);
  }
  visit(0, 'base', 1, new Set());
  return Object.fromEntries([...mix].map(([k,v]) => [k, Object.fromEntries(v)]));
}

if (process.argv[1] && pathToFileURL(process.argv[1]).href === import.meta.url) {
  const graph = JSON.parse(readFileSync('work/movement.json'));
  const params = Object.fromEntries(process.argv.slice(2).map(pair => {
    const [name, value] = pair.split('=');
    if (!graph.some(n => n.x === name)) throw new Error('未知参数 ' + name);
    return [name, Number(value)];
  }));
  console.log(sampleMovement(graph, params));
}
