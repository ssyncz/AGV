import * as THREE from 'three'

export const nodeColors = {
  parking: 0x738b80, pickup: 0x369972, dropoff: 0xbb8a37, charging: 0x816ac7,
}
const vehicleColors = {
  idle: 0x3a9d75, busy: 0x428bc8, charging: 0xd1a74c, offline: 0xa44d54, error: 0xd15a4f,
}

export function disposeLayer(layer) {
  const geometries = new Set()
  const materials = new Set()
  layer.traverse(object => {
    if (object.isMesh || object.isLine) geometries.add(object.geometry)
    if (object.material) materials.add(object.material)
  })
  geometries.forEach(geometry => geometry.dispose())
  materials.forEach(material => {
    material.map?.dispose()
    material.dispose()
  })
  layer.clear()
}

export function world(x, y, height = 0) {
  return new THREE.Vector3(x, height, -y)
}

function box(parent, material, width, height, depth, x, y, z) {
  const mesh = new THREE.Mesh(new THREE.BoxGeometry(width, height, depth), material)
  mesh.position.set(x, y, z)
  parent.add(mesh)
  return mesh
}

function disc(parent, color, x, y, radius, height) {
  const mesh = new THREE.Mesh(
    new THREE.CircleGeometry(radius, 24), new THREE.MeshBasicMaterial({ color }),
  )
  mesh.rotation.x = -Math.PI / 2
  mesh.position.copy(world(x, y, height))
  parent.add(mesh)
  return mesh
}

function label(text, scale, height, color = '#f8f6ed') {
  const canvas = document.createElement('canvas')
  const ctx = canvas.getContext('2d')
  const font = '600 32px "Microsoft YaHei", sans-serif'
  ctx.font = font
  canvas.width = Math.ceil(ctx.measureText(text).width) + 36
  canvas.height = 52
  ctx.font = font
  ctx.fillStyle = '#1d2d32'
  ctx.beginPath()
  ctx.roundRect(1, 1, canvas.width - 2, 50, 10)
  ctx.fill()
  ctx.textBaseline = 'middle'
  ctx.fillStyle = color
  ctx.fillText(text, 18, 27)
  const texture = new THREE.CanvasTexture(canvas)
  texture.colorSpace = THREE.SRGBColorSpace
  const tag = new THREE.Sprite(new THREE.SpriteMaterial({ map: texture, depthWrite: false }))
  tag.scale.set(scale * canvas.width / 52, scale, 1)
  tag.position.y = height
  return tag
}

function bar(parent, material, from, to, width, height = 0.03) {
  const direction = to.clone().sub(from)
  const length = direction.length()
  if (length < .0001) return
  const mid = from.clone().lerp(to, .5)
  const mesh = box(parent, material, width, height, length, mid.x, mid.y, mid.z)
  mesh.rotation.y = Math.atan2(direction.x, direction.z)
}

export function drawWarehouse(layer, nodes, edges, obstacles, lookup, dark) {
  const xs = nodes.map(node => node.x)
  const ys = nodes.map(node => node.y)
  for (const item of obstacles) {
    xs.push(item.x, item.x + item.width)
    ys.push(item.y, item.y + item.height)
  }
  const minX = Math.min(0, ...xs) - .85
  const maxX = Math.max(2, ...xs) + .85
  const minY = Math.min(0, ...ys) - .85
  const maxY = Math.max(2, ...ys) + .85
  const width = maxX - minX
  const depth = maxY - minY
  const center = world((minX + maxX) / 2, (minY + maxY) / 2)
  const basic = color => new THREE.MeshBasicMaterial({ color })
  const standard = color => new THREE.MeshStandardMaterial({ color, roughness: .86 })
  box(layer, standard(dark ? 0x303e45 : 0xdedbd0), width, .26, depth, center.x, -.13, center.z)
  const grid = []
  const spacing = Math.max(1, Math.ceil(Math.max(width, depth) / 36))
  for (let x = Math.ceil(minX); x < maxX; x += spacing) {
    grid.push(world(x, minY, .005), world(x, maxY, .005))
  }
  for (let y = Math.ceil(minY); y < maxY; y += spacing) {
    grid.push(world(minX, y, .005), world(maxX, y, .005))
  }
  layer.add(new THREE.LineSegments(
    new THREE.BufferGeometry().setFromPoints(grid),
    new THREE.LineBasicMaterial({ color: dark ? 0x3d4c52 : 0xcac8be }),
  ))
  const road = basic(dark ? 0x495c62 : 0xb9c6bd)
  const beam = standard(dark ? 0x657c87 : 0x6b8291)
  const shelf = standard(dark ? 0x4c646e : 0x9dadb2)
  const cartons = [standard(0xb6864e), standard(0xcfab75), standard(0x879da0)]
  for (const edge of edges) {
    const a = lookup.get(edge.start_node)
    const b = lookup.get(edge.end_node)
    if (edge.is_active !== false && a && b) bar(layer, road, world(a.x, a.y, .012), world(b.x, b.y, .012), .46, .012)
  }
  for (const item of obstacles) {
    if (item.width <= 0 || item.height <= 0) continue
    const x = item.x + item.width / 2
    const z = -(item.y + item.height / 2)
    const w = item.width * .84
    const d = item.height * .84
    const h = .72 + (Number(item.id) % 3) * .14
    box(layer, shelf, w, .07, d, x, .055, z)
    box(layer, shelf, w, .055, d, x, h * .49, z)
    box(layer, beam, w, .06, d, x, h, z)
    for (const dx of [-1, 1]) for (const dz of [-1, 1]) {
      const post = Math.min(.05, w / 4, d / 4)
      box(layer, beam, post, h, post, x + dx * w * .47, h / 2, z + dz * d * .47)
    }
    const material = cartons[(Number(item.id) || 0) % cartons.length]
    box(layer, material, w * .71, h * .28, d * .69, x, h * .28, z)
    box(layer, material, w * .6, h * .22, d * .64, x, h * .66, z)
  }
  for (const node of nodes) {
    if (node.is_active === false) continue
    const color = nodeColors[node.node_type]
    if (!color) {
      disc(layer, dark ? 0x9cb2b3 : 0x7b8d88, node.x, node.y, .045, .025)
      continue
    }
    disc(layer, color, node.x, node.y, .29, .026)
    const tag = label(node.code, .27, .27)
    tag.position.add(world(node.x, node.y - .24))
    layer.add(tag)
  }
  return { center, span: Math.max(width, depth) }
}

export function drawPaths(layer, routes, manual, lookup) {
  for (const route of routes) {
    const loaded = new THREE.MeshBasicMaterial({ color: route.color, transparent: true, opacity: route.opacity })
    const empty = new THREE.MeshBasicMaterial({ color: route.color, transparent: true, opacity: route.opacity * .75 })
    const height = route.showMarkers ? .023 : 0
    drawPath(layer, route.loadedNodes, lookup, loaded, .125, false, .043 + height)
    drawPath(layer, route.deadheadNodes, lookup, empty, .085, true, .056 + height)
    if (route.showMarkers) {
      const stops = new Map()
      for (const [id, text, color] of [
        [route.startNode, '出发', 0x537eaf],
        [route.pickupNode, '取货', nodeColors.pickup],
        [route.dropoffNode, '放货', nodeColors.dropoff],
      ]) {
        const previous = stops.get(id)
        stops.set(id, { text: previous ? `${previous.text} / ${text}` : text, color })
      }
      for (const [id, stop] of stops) routePin(layer, lookup.get(id), stop.text, stop.color, .55)
    }
  }
  if (manual?.length) {
    const material = new THREE.MeshBasicMaterial({ color: 0x397ec2 })
    drawPath(layer, manual, lookup, material, .15, false, .083)
    routePin(layer, lookup.get(manual[0]), '起点', 0x397ec2, .45)
    routePin(layer, lookup.get(manual.at(-1)), '终点', 0x816ac7, .65)
  }
}

function routePin(layer, node, text, color, height) {
  if (!node) return
  disc(layer, color, node.x, node.y, .18, .09)
  const tag = label(text, .25, height)
  tag.position.add(world(node.x, node.y))
  layer.add(tag)
}

function drawPath(layer, nodes, lookup, material, width, dashed, y) {
  let used = false
  for (let i = 1; i < nodes.length; i += 1) {
    const a = lookup.get(nodes[i - 1])
    const b = lookup.get(nodes[i])
    if (!a || !b) continue
    const from = world(a.x, a.y, y)
    const to = world(b.x, b.y, y)
    const distance = from.distanceTo(to)
    if (!distance) continue
    used = true
    if (!dashed) {
      bar(layer, material, from, to, width)
      continue
    }
    for (let start = 0; start < distance; start += .285) {
      const end = Math.min(distance, start + .15)
      bar(layer, material, from.clone().lerp(to, start / distance), from.clone().lerp(to, end / distance), width)
    }
  }
  if (!used) material.dispose()
}

export function makeVehicle(code, status, caption = code) {
  const group = new THREE.Group()
  const color = vehicleColors[status] ?? vehicleColors.busy
  const body = new THREE.MeshStandardMaterial({ color, roughness: .58, metalness: .08 })
  const trim = new THREE.MeshStandardMaterial({ color: 0x243942 })
  const hub = new THREE.MeshStandardMaterial({ color: 0x8da3a8, metalness: .25 })
  const frontLight = new THREE.MeshBasicMaterial({ color: 0xeaf6da })
  const loadBox = new THREE.MeshStandardMaterial({ color: 0xd2a56a })
  const footprint = disc(group, color, 0, 0, .42, .081)
  footprint.visible = false
  box(group, trim, .48, .105, .64, 0, .125, 0)
  box(group, body, .5, .13, .66, 0, .226, 0)
  box(group, trim, .36, .025, .42, 0, .30, -.04)
  box(group, frontLight, .25, .034, .026, 0, .238, .335)
  const cargo = box(group, loadBox, .34, .19, .32, 0, .405, -.065)
  cargo.visible = false
  for (const x of [-.247, .247]) for (const z of [-.21, .21]) {
    const wheel = new THREE.Mesh(new THREE.CylinderGeometry(.088, .088, .072, 12), trim)
    wheel.rotation.z = Math.PI / 2
    wheel.position.set(x, .088, z)
    group.add(wheel)
    const cap = new THREE.Mesh(new THREE.CylinderGeometry(.038, .038, .077, 10), hub)
    cap.rotation.z = Math.PI / 2
    cap.position.copy(wheel.position)
    group.add(cap)
  }
  const tag = label(caption, .27, .74)
  group.add(tag)
  group.userData = { footprint, cargo, body }
  return group
}
