// Cảnh 3D của trại (tái sử dụng từ CrabShare Twin scene.ts):
// một InstancedMesh cho toàn bộ hộp, khung kệ instanced, raycast click & hover, tween focus khi tìm hộp.
import * as THREE from 'three'
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js'
import { BOX_SIZE, RACK_GEOMETRY, type FarmLayout } from './layout3d'

export interface SceneCallbacks {
  onPick(index: number | null): void
  onHover(index: number | null, clientX: number, clientY: number): void
  onPickGhost?(index: number): void
  onHoverGhost?(index: number | null, clientX: number, clientY: number): void
}

interface PickHit {
  kind: 'box' | 'ghost'
  index: number
}

const CLICK_SLOP_PX = 6

function textSprite(text: string, height: number, color: string, background: string) {
  const canvas = document.createElement('canvas')
  const ctx = canvas.getContext('2d')!
  const font = '600 44px system-ui, -apple-system, "Segoe UI", sans-serif'
  ctx.font = font
  const w = Math.ceil(ctx.measureText(text).width) + 36
  canvas.width = w
  canvas.height = 68
  ctx.font = font
  ctx.fillStyle = background
  ctx.beginPath()
  ctx.roundRect(0, 0, w, 68, 16)
  ctx.fill()
  ctx.fillStyle = color
  ctx.textBaseline = 'middle'
  ctx.fillText(text, 18, 36)
  const texture = new THREE.CanvasTexture(canvas)
  texture.colorSpace = THREE.SRGBColorSpace
  texture.anisotropy = 4
  const sprite = new THREE.Sprite(new THREE.SpriteMaterial({ map: texture, transparent: true }))
  sprite.scale.set((height * w) / 68, height, 1)
  return sprite
}

export class FarmScene {
  readonly canvas: HTMLCanvasElement
  private readonly container: HTMLElement
  private readonly cb: SceneCallbacks
  private readonly renderer: THREE.WebGLRenderer
  private readonly scene = new THREE.Scene()
  private readonly camera = new THREE.PerspectiveCamera(42, 1, 0.05, 600)
  private readonly controls: OrbitControls
  private readonly farm = new THREE.Group()
  private readonly ghostGroup = new THREE.Group()
  private readonly raycaster = new THREE.Raycaster()
  private readonly pointer = new THREE.Vector2()
  private readonly clock = new THREE.Clock()
  private readonly colorCache = new Map<string, THREE.Color>()
  private readonly resizeObserver: ResizeObserver
  private readonly selection: THREE.Group
  private readonly hoverBox: THREE.LineSegments
  private boxes: THREE.InstancedMesh | null = null
  private ghostBoxes: THREE.InstancedMesh | null = null
  private ghostPositions: Float32Array | null = null
  private layout: FarmLayout | null = null
  private rackLabels: THREE.Sprite[] = []
  private rowLabels: THREE.Sprite[] = []
  private hasFitted = false
  private tween: { t: number; fromT: THREE.Vector3; toT: THREE.Vector3; fromC: THREE.Vector3; toC: THREE.Vector3 } | null = null
  private down: { x: number; y: number } | null = null
  private hoverTarget: PickHit | null = null
  private hoverQueued: PointerEvent | null = null
  private frame = 0
  private disposed = false

  constructor(container: HTMLElement, cb: SceneCallbacks) {
    this.container = container
    this.cb = cb
    this.renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' })
    this.renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2))
    this.canvas = this.renderer.domElement
    this.canvas.style.display = 'block'
    this.canvas.style.width = '100%'
    this.canvas.style.height = '100%'
    this.canvas.style.touchAction = 'none'
    container.appendChild(this.canvas)

    this.scene.background = new THREE.Color('#e9eff4')
    this.scene.fog = new THREE.Fog('#e9eff4', 60, 160)
    this.scene.add(new THREE.HemisphereLight('#ffffff', '#8d9aa8', 1.5))
    const sun = new THREE.DirectionalLight('#ffffff', 1.6)
    sun.position.set(10, 18, 8)
    this.scene.add(sun)
    const floor = new THREE.Mesh(new THREE.PlaneGeometry(400, 400), new THREE.MeshLambertMaterial({ color: '#d8e1e8' }))
    floor.rotation.x = -Math.PI / 2
    this.scene.add(floor)
    const grid = new THREE.GridHelper(400, 400, '#c3ced8', '#cdd7e0')
    grid.position.y = 0.002
    this.scene.add(grid)
    this.scene.add(this.farm)
    this.scene.add(this.ghostGroup)

    const { w, h, d } = BOX_SIZE
    const glow = new THREE.Mesh(
      new THREE.BoxGeometry(w + 0.06, h + 0.06, d + 0.06),
      new THREE.MeshBasicMaterial({ color: '#facc15', transparent: true, opacity: 0.35, depthWrite: false }),
    )
    const edge = new THREE.LineSegments(
      new THREE.EdgesGeometry(new THREE.BoxGeometry(w + 0.07, h + 0.07, d + 0.07)),
      new THREE.LineBasicMaterial({ color: '#111827' }),
    )
    this.selection = new THREE.Group()
    this.selection.add(glow, edge)
    this.selection.visible = false
    this.selection.renderOrder = 2
    this.scene.add(this.selection)
    this.hoverBox = new THREE.LineSegments(
      new THREE.EdgesGeometry(new THREE.BoxGeometry(w + 0.04, h + 0.04, d + 0.04)),
      new THREE.LineBasicMaterial({ color: '#0f172a', transparent: true, opacity: 0.55 }),
    )
    this.hoverBox.visible = false
    this.scene.add(this.hoverBox)

    this.controls = new OrbitControls(this.camera, this.canvas)
    this.controls.enableDamping = true
    this.controls.dampingFactor = 0.09
    this.controls.maxPolarAngle = Math.PI * 0.48
    this.controls.minDistance = 1.2
    this.controls.screenSpacePanning = true
    this.controls.zoomToCursor = true

    this.canvas.addEventListener('pointerdown', this.onDown)
    this.canvas.addEventListener('pointerup', this.onUp)
    this.canvas.addEventListener('pointermove', this.onMove)
    this.canvas.addEventListener('pointerleave', this.onLeave)
    this.resizeObserver = new ResizeObserver(() => this.resize())
    this.resizeObserver.observe(container)
    this.resize()
    this.loop()
  }

  setLayout(layout: FarmLayout) {
    this.clearFarm()
    this.layout = layout
    const n = layout.positions.length / 3
    if (n === 0) return

    const { w, h, d } = BOX_SIZE
    const m = new THREE.Matrix4()

    const boxGeo = new THREE.BoxGeometry(w, h, d)
    const boxes = new THREE.InstancedMesh(boxGeo, new THREE.MeshLambertMaterial({ color: '#ffffff' }), n)
    const white = new THREE.Color('#ffffff')
    for (let i = 0; i < n; i++) {
      m.makeTranslation(layout.positions[i * 3], layout.positions[i * 3 + 1], layout.positions[i * 3 + 2])
      boxes.setMatrixAt(i, m)
      boxes.setColorAt(i, white)
    }
    boxes.instanceMatrix.needsUpdate = true
    boxes.computeBoundingSphere()
    this.boxes = boxes
    this.farm.add(boxes)

    const unitEdges = new THREE.EdgesGeometry(boxGeo).getAttribute('position').array as Float32Array
    const edges = new Float32Array(unitEdges.length * n)
    for (let i = 0; i < n; i++) {
      for (let k = 0; k < unitEdges.length; k += 3) {
        edges[i * unitEdges.length + k] = unitEdges[k] + layout.positions[i * 3]
        edges[i * unitEdges.length + k + 1] = unitEdges[k + 1] + layout.positions[i * 3 + 1]
        edges[i * unitEdges.length + k + 2] = unitEdges[k + 2] + layout.positions[i * 3 + 2]
      }
    }
    const edgeGeo = new THREE.BufferGeometry()
    edgeGeo.setAttribute('position', new THREE.BufferAttribute(edges, 3))
    this.farm.add(new THREE.LineSegments(edgeGeo, new THREE.LineBasicMaterial({ color: '#334155', transparent: true, opacity: 0.28 })))

    const { TIER_PITCH, BASE_Y } = RACK_GEOMETRY
    const metal = new THREE.MeshLambertMaterial({ color: '#8f9cab' })
    const unit = new THREE.BoxGeometry(1, 1, 1)
    const postCount = layout.racks.length * 4
    const shelfCount = layout.racks.reduce((sum, r) => sum + r.tiers, 0)
    const posts = new THREE.InstancedMesh(unit, metal, postCount)
    const shelves = new THREE.InstancedMesh(unit, metal, shelfCount)
    const pipes = new THREE.InstancedMesh(new THREE.CylinderGeometry(1, 1, 1, 10), new THREE.MeshLambertMaterial({ color: '#cbd5e1' }), layout.racks.length)
    const s = new THREE.Vector3()
    const q = new THREE.Quaternion()
    const q90 = new THREE.Quaternion().setFromAxisAngle(new THREE.Vector3(0, 0, 1), Math.PI / 2)
    const p = new THREE.Vector3()
    let pi = 0
    let si = 0
    layout.racks.forEach((r, ri) => {
      const top = BASE_Y + r.tiers * TIER_PITCH + 0.02
      for (const x of [r.x0 - 0.04, r.x1 + 0.04]) for (const z of [r.z - 0.23, r.z + 0.23]) {
        posts.setMatrixAt(pi++, m.compose(p.set(x, top / 2, z), q.identity(), s.set(0.04, top, 0.04)))
      }
      for (let t = 0; t < r.tiers; t++) {
        const y = BASE_Y + t * TIER_PITCH - 0.012
        shelves.setMatrixAt(si++, m.compose(p.set((r.x0 + r.x1) / 2, y, r.z), q.identity(), s.set(r.x1 - r.x0 + 0.1, 0.02, 0.48)))
      }
      const len = r.x1 - r.x0 + 0.1
      pipes.setMatrixAt(ri, m.compose(p.set((r.x0 + r.x1) / 2, top + 0.06, r.z - 0.17), q90, s.set(0.03, len, 0.03)))
    })
    posts.instanceMatrix.needsUpdate = true
    shelves.instanceMatrix.needsUpdate = true
    pipes.instanceMatrix.needsUpdate = true
    this.farm.add(posts, shelves, pipes)

    this.rackLabels = []
    this.rowLabels = []
    for (const r of layout.racks) {
      const label = textSprite(r.label, 0.14, '#0f172a', 'rgba(255,255,255,0.92)')
      label.position.set((r.x0 + r.x1) / 2, BASE_Y + r.tiers * TIER_PITCH + 0.2, r.z)
      this.rackLabels.push(label)
      this.farm.add(label)
    }
    for (const row of layout.rows) {
      const label = textSprite(`Dãy ${row.rowCode}`, 0.19, '#ffffff', 'rgba(15,118,110,0.92)')
      label.position.set(row.x, 0.24, row.z)
      this.rowLabels.push(label)
      this.farm.add(label)
    }

    this.selection.visible = false
    this.hoverBox.visible = false
    this.hasFitted = false
    this.fitCamera()
  }

  setColors(colors: string[]) {
    if (!this.boxes) return
    const n = Math.min(colors.length, this.boxes.count)
    for (let i = 0; i < n; i++) {
      let c = this.colorCache.get(colors[i])
      if (!c) {
        c = new THREE.Color(colors[i])
        this.colorCache.set(colors[i], c)
      }
      this.boxes.setColorAt(i, c)
    }
    if (this.boxes.instanceColor) this.boxes.instanceColor.needsUpdate = true
  }

  setGhosts(positions: Float32Array) {
    this.clearGhosts()
    this.ghostPositions = positions
    const n = positions.length / 3
    if (n === 0) {
      if (this.hoverTarget?.kind === 'ghost') this.setHover(null, 0, 0)
      return
    }

    const { w, h, d } = BOX_SIZE
    const m = new THREE.Matrix4()
    const boxGeo = new THREE.BoxGeometry(w * 0.96, h * 0.96, d * 0.96)
    const ghostMat = new THREE.MeshBasicMaterial({
      color: '#0f766e',
      transparent: true,
      opacity: 0.18,
      depthWrite: false,
    })
    const ghostBoxes = new THREE.InstancedMesh(boxGeo, ghostMat, n)
    for (let i = 0; i < n; i++) {
      m.makeTranslation(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2])
      ghostBoxes.setMatrixAt(i, m)
    }
    ghostBoxes.instanceMatrix.needsUpdate = true
    ghostBoxes.computeBoundingSphere()
    ghostBoxes.renderOrder = 1
    this.ghostBoxes = ghostBoxes
    this.ghostGroup.add(ghostBoxes)

    const unitEdges = new THREE.EdgesGeometry(boxGeo).getAttribute('position').array as Float32Array
    const edges = new Float32Array(unitEdges.length * n)
    for (let i = 0; i < n; i++) {
      for (let k = 0; k < unitEdges.length; k += 3) {
        edges[i * unitEdges.length + k] = unitEdges[k] + positions[i * 3]
        edges[i * unitEdges.length + k + 1] = unitEdges[k + 1] + positions[i * 3 + 1]
        edges[i * unitEdges.length + k + 2] = unitEdges[k + 2] + positions[i * 3 + 2]
      }
    }
    const edgeGeo = new THREE.BufferGeometry()
    edgeGeo.setAttribute('position', new THREE.BufferAttribute(edges, 3))
    this.ghostGroup.add(
      new THREE.LineSegments(
        edgeGeo,
        new THREE.LineBasicMaterial({ color: '#0f766e', transparent: true, opacity: 0.72 }),
      ),
    )
  }

  setSelected(index: number | null, focus: boolean) {
    if (!this.layout || index === null || index < 0 || index * 3 >= this.layout.positions.length) {
      this.selection.visible = false
      return
    }
    const pos = new THREE.Vector3().fromArray(this.layout.positions, index * 3)
    this.selection.position.copy(pos)
    this.selection.visible = true
    if (focus) {
      const dir = this.camera.position.clone().sub(this.controls.target).normalize()
      if (dir.y < 0.35) dir.setY(0.35).normalize()
      const dist = Math.min(this.camera.position.distanceTo(this.controls.target), 3.6)
      this.tween = {
        t: 0,
        fromT: this.controls.target.clone(),
        toT: pos,
        fromC: this.camera.position.clone(),
        toC: pos.clone().addScaledVector(dir, dist),
      }
    }
  }

  focusRack(rowCode: string, rackNo: number) {
    if (!this.layout) return
    const rack = this.layout.racks.find((r) => r.rowCode === rowCode && r.rackNo === rackNo)
    if (!rack) return
    const { BASE_Y, TIER_PITCH } = RACK_GEOMETRY
    const cx = (rack.x0 + rack.x1) / 2
    const cy = BASE_Y + (rack.tiers * TIER_PITCH) / 2
    const width = Math.max(rack.x1 - rack.x0, 1)
    const height = Math.max(rack.tiers * TIER_PITCH + 0.4, 1)
    const vfov = (this.camera.fov * Math.PI) / 180
    const hfov = 2 * Math.atan(Math.tan(vfov / 2) * this.camera.aspect)
    const fitW = (width / 2 + 0.45) / Math.tan(hfov / 2)
    const fitH = (height / 2 + 0.45) / Math.tan(vfov / 2)
    const dist = Math.max(fitW, fitH, 2.8) * 1.08
    const dir = new THREE.Vector3(0, 0.42, 0.91).normalize()
    const toT = new THREE.Vector3(cx, cy, rack.z)
    this.tween = {
      t: 0,
      fromT: this.controls.target.clone(),
      toT,
      fromC: this.camera.position.clone(),
      toC: toT.clone().addScaledVector(dir, dist),
    }
  }

  fitCamera() {
    if (!this.layout) return
    const { x, y, z } = this.layout.size
    const vfov = (this.camera.fov * Math.PI) / 180
    const hfov = 2 * Math.atan(Math.tan(vfov / 2) * this.camera.aspect)
    const fitW = (x / 2 + 0.5) / Math.tan(hfov / 2)
    const fitH = ((z + y) / 2 + 0.5) / Math.tan(vfov / 2)
    const dist = Math.max(fitW * (this.camera.aspect < 1 ? 0.7 : 1), fitH, 2.8) * 1.06
    if (this.scene.fog instanceof THREE.Fog) {
      this.scene.fog.near = Math.max(60, dist * 2.2)
      this.scene.fog.far = Math.max(160, dist * 5)
    }
    if (this.camera.far < dist * 6) {
      this.camera.far = Math.max(600, dist * 6)
      this.camera.updateProjectionMatrix()
    }
    const dir = new THREE.Vector3(0, 0.52, 0.85).normalize()
    this.controls.target.set(0, Math.min(1, y / 2), 0)
    this.camera.position.copy(this.controls.target).addScaledVector(dir, dist)
    this.controls.maxDistance = dist * 2.5 + 8
    this.tween = null
    this.controls.update()
    if (this.container.clientWidth > 20 && this.container.clientHeight > 20) {
      this.hasFitted = true
    }
  }

  private pick(e: PointerEvent): PickHit | null {
    const targets: THREE.Object3D[] = []
    if (this.boxes) targets.push(this.boxes)
    if (this.ghostBoxes) targets.push(this.ghostBoxes)
    if (targets.length === 0) return null
    const rect = this.canvas.getBoundingClientRect()
    this.pointer.set(((e.clientX - rect.left) / rect.width) * 2 - 1, -((e.clientY - rect.top) / rect.height) * 2 + 1)
    this.raycaster.setFromCamera(this.pointer, this.camera)
    const hit = this.raycaster.intersectObjects(targets, false)[0]
    if (!hit || hit.instanceId === undefined) return null
    return {
      kind: hit.object === this.ghostBoxes ? 'ghost' : 'box',
      index: hit.instanceId,
    }
  }

  private onDown = (e: PointerEvent) => {
    this.down = { x: e.clientX, y: e.clientY }
    this.tween = null
  }

  private onUp = (e: PointerEvent) => {
    if (!this.down) return
    const moved = Math.hypot(e.clientX - this.down.x, e.clientY - this.down.y)
    this.down = null
    if (moved > CLICK_SLOP_PX || e.button !== 0) return
    const hit = this.pick(e)
    if (hit?.kind === 'ghost') {
      this.cb.onPickGhost?.(hit.index)
      return
    }
    this.cb.onPick(hit ? hit.index : null)
  }

  private onMove = (e: PointerEvent) => {
    this.hoverQueued = e
  }

  private onLeave = () => {
    this.hoverQueued = null
    this.setHover(null, 0, 0)
  }

  private setHover(target: PickHit | null, x: number, y: number) {
    if (
      target?.kind === 'box' &&
      this.layout &&
      target.index * 3 < this.layout.positions.length
    ) {
      this.hoverBox.position.fromArray(this.layout.positions, target.index * 3)
      this.hoverBox.visible = true
      this.canvas.style.cursor = 'pointer'
    } else if (
      target?.kind === 'ghost' &&
      this.ghostPositions &&
      target.index * 3 < this.ghostPositions.length
    ) {
      this.hoverBox.position.fromArray(this.ghostPositions, target.index * 3)
      this.hoverBox.visible = true
      this.canvas.style.cursor = 'pointer'
    } else {
      this.hoverBox.visible = false
      this.canvas.style.cursor = 'grab'
    }

    const changed =
      target?.kind !== this.hoverTarget?.kind || target?.index !== this.hoverTarget?.index
    if (changed || target !== null) {
      if (target?.kind === 'ghost') {
        if (this.hoverTarget?.kind === 'box') this.cb.onHover(null, 0, 0)
        this.cb.onHoverGhost?.(target.index, x, y)
      } else if (target?.kind === 'box') {
        if (this.hoverTarget?.kind === 'ghost') this.cb.onHoverGhost?.(null, 0, 0)
        this.cb.onHover(target.index, x, y)
      } else {
        this.cb.onHover(null, 0, 0)
        this.cb.onHoverGhost?.(null, 0, 0)
      }
    }
    this.hoverTarget = target
  }

  private resize() {
    const w = Math.max(1, this.container.clientWidth)
    const h = Math.max(1, this.container.clientHeight)
    this.renderer.setSize(w, h, false)
    this.camera.aspect = w / h
    this.camera.updateProjectionMatrix()
    if (!this.hasFitted && this.layout && w > 20 && h > 20) {
      this.fitCamera()
    }
  }

  private loop = () => {
    if (this.disposed) return
    this.frame = requestAnimationFrame(this.loop)
    const dt = Math.min(this.clock.getDelta(), 0.1)

    if (this.hoverQueued && !this.down) {
      const e = this.hoverQueued
      this.hoverQueued = null
      this.setHover(this.pick(e), e.clientX, e.clientY)
    }
    if (this.tween) {
      this.tween.t = Math.min(1, this.tween.t + dt / 0.6)
      const k = 1 - (1 - this.tween.t) ** 3
      this.controls.target.lerpVectors(this.tween.fromT, this.tween.toT, k)
      this.camera.position.lerpVectors(this.tween.fromC, this.tween.toC, k)
      if (this.tween.t >= 1) this.tween = null
    }
    // Chống chồng nhãn theo khoảng cách zoom: xa hiện Dãy, gần hiện Kệ.
    if (this.rowLabels.length > 0) {
      const camDist = this.camera.position.distanceTo(this.controls.target)
      const showRows = camDist > 8.5
      for (const s of this.rowLabels) s.visible = showRows
      for (const s of this.rackLabels) s.visible = !showRows
    }
    this.controls.update()
    this.renderer.render(this.scene, this.camera)
  }

  private clearFarm() {
    this.farm.traverse((o) => {
      const obj = o as THREE.Mesh
      if (obj.geometry) obj.geometry.dispose()
      const mat = obj.material as THREE.Material | THREE.Material[] | undefined
      if (mat) for (const mm of Array.isArray(mat) ? mat : [mat]) {
        const map = (mm as THREE.SpriteMaterial).map
        if (map) map.dispose()
        mm.dispose()
      }
    })
    this.farm.clear()
    this.boxes = null
  }

  private clearGhosts() {
    this.ghostGroup.traverse((o) => {
      const obj = o as THREE.Mesh
      if (obj.geometry) obj.geometry.dispose()
      const mat = obj.material as THREE.Material | THREE.Material[] | undefined
      if (mat) for (const mm of Array.isArray(mat) ? mat : [mat]) mm.dispose()
    })
    this.ghostGroup.clear()
    this.ghostBoxes = null
    this.ghostPositions = null
  }

  dispose() {
    this.disposed = true
    cancelAnimationFrame(this.frame)
    this.resizeObserver.disconnect()
    this.canvas.removeEventListener('pointerdown', this.onDown)
    this.canvas.removeEventListener('pointerup', this.onUp)
    this.canvas.removeEventListener('pointermove', this.onMove)
    this.canvas.removeEventListener('pointerleave', this.onLeave)
    this.controls.dispose()
    this.clearFarm()
    this.clearGhosts()
    this.scene.traverse((o) => {
      const obj = o as THREE.Mesh
      if (obj.geometry) obj.geometry.dispose()
      const mat = obj.material as THREE.Material | THREE.Material[] | undefined
      if (mat) for (const mm of Array.isArray(mat) ? mat : [mat]) mm.dispose()
    })
    this.renderer.dispose()
    this.renderer.forceContextLoss()
    this.canvas.remove()
  }
}
