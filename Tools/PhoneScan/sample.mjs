export function sample() {
  const project = ([x, y]) => [
    0.5 + (0.12 * (x - 3)) / (1.5 - 0.1 * y),
    0.15 + (0.13 * y) / (1.5 - 0.1 * y),
  ]
  const room = [
    [0, 0],
    [6, 0],
    [5, 5],
    [0, 5],
  ].map(project)
  const ref = [
    [2, 2],
    [4, 2],
    [4, 3],
    [2, 3],
  ].map(project)
  return { mode: 'floor', marks: [...ref, ...room], width: 2, depth: 1, height: 2.7, demo: true }
}
