// Cảnh 3D của trại (tái sử dụng từ CrabShare Twin scene.ts):
// một InstancedMesh cho toàn bộ hộp, khung kệ instanced, raycast click & hover, tween focus khi tìm hộp.
import * as THREE from 'three'
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js'
import { BOX_SIZE, RACK_GEOMETRY, type FarmLayout } from './layout3d'

export interface SceneCallbacks {
  allowRackZoom?: boolean
  onPick(index: number | null): void
  onHover(index: number | null, clientX: number, clientY: number): void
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
  private readonly raycaster = new THREE.Raycaster()
  private readonly pointer = new THREE.Vector2()
  private lastFrameAt = performance.now()
  private readonly colorCache = new Map<string, THREE.Color>()
  private readonly resizeObserver: ResizeObserver
  private readonly selection: THREE.Group
  private readonly hoverBox: THREE.LineSegments
  private boxes: THREE.InstancedMesh | null = null
  private layout: FarmLayout | null = null
  private rackLabels: THREE.Sprite[] = []
  private rowLabels: THREE.Sprite[] = []
  private hasFitted = false
  private tween: { t: number; fromT: THREE.Vector3; toT: THREE.Vector3; fromC: THREE.Vector3; toC: THREE.Vector3 } | null = null
  private down: { x: number; y: number } | null = null
  private hoverIndex: number | null = null
  private hoverQueued: PointerEvent | null = null
  private frame = 0
  private readonly markers = new THREE.Group()
  private criticalOutline: THREE.MeshBasicMaterial | null = null
  private readonly reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)')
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
    this.scene.add(this.farm, this.markers)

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

    const boxEdges = new THREE.EdgesGeometry(boxGeo)
    const unitEdges = boxEdges.getAttribute('position').array as Float32Array
    boxEdges.dispose()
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

  setMarkers(markers: { index: number; style: { symbol: string; color: string; ink: string; bg: string }; critical: boolean }[]) {
    this.clearMarkers()
    if (!this.layout) return
    const size = BOX_SIZE
    const mesh = markers.some((marker) => marker.critical) ? new THREE.InstancedMesh(
      new THREE.BoxGeometry(size.w + 0.022, size.h + 0.022, size.d + 0.022),
      new THREE.MeshBasicMaterial({ wireframe: true, transparent: true, color: '#fff', opacity: 0.7 }),
      markers.filter((marker) => marker.critical).length,
    ) : null
    const matrix = new THREE.Matrix4()
    const position = new THREE.Vector3()
    for (const critical of [false, true]) {
      const group = markers.filter((marker) => marker.critical === critical)
      if (!group.length) continue
      const { style } = group[0]
      const sample = textSprite(style.symbol, 0.13, style.ink, style.bg)
      const icons = new THREE.InstancedMesh(
        new THREE.PlaneGeometry(sample.scale.x, sample.scale.y),
        new THREE.MeshBasicMaterial({ map: sample.material.map, transparent: true, depthWrite: false, side: THREE.DoubleSide }),
        group.length,
      )
      sample.material.dispose()
      group.forEach(({ index }, iconIndex) => {
        position.fromArray(this.layout!.positions, index * 3)
        if (critical) mesh?.setMatrixAt(iconIndex, matrix.makeTranslation(position.x, position.y, position.z))
        icons.setMatrixAt(iconIndex, matrix.makeTranslation(position.x, position.y + size.h * 0.27, position.z + size.d * 0.53))
      })
      this.markers.add(icons)
    }
    if (mesh) {
      this.criticalOutline = mesh.material as THREE.MeshBasicMaterial
      this.markers.add(mesh)
    }
  }

  private clearMarkers() {
    for (const child of this.markers.children) {
      if (child instanceof THREE.InstancedMesh) {
        child.geometry.dispose()
        const material = child.material as THREE.MeshBasicMaterial
        material.map?.dispose()
        material.dispose()
        child.dispose()
      }
    }
    this.markers.clear()
    this.criticalOutline = null
  }

  setSelected(index: number | null, focus: boolean) {
    if (!this.layout || index === null || index < 0 || index * 3 >= this.layout.positions.length) {
      this.selection.visible = false
      this.tween = null
      return
    }
    const pos = new THREE.Vector3().fromArray(this.layout.positions, index * 3)
    this.selection.position.copy(pos)
    this.selection.visible = true
    if (focus) {
      const dir = this.camera.position.clone().sub(this.controls.target).normalize()
      if (dir.y < 0.35) dir.setY(0.35).normalize()
      const dist = Math.min(this.camera.position.distanceTo(this.controls.target), 3.6)
      this.flyTo(pos, pos.clone().addScaledVector(dir, dist))
    }
  }

  private flyTo(target: THREE.Vector3, camera: THREE.Vector3) {
    if (this.reducedMotion.matches) {
      this.tween = null
      this.controls.target.copy(target)
      this.camera.position.copy(camera)
      this.controls.update()
      return
    }
    this.tween = {
      t: 0,
      fromT: this.controls.target.clone(), toT: target,
      fromC: this.camera.position.clone(), toC: camera,
    }
  }

  focusRack(index: number) {
    const rack = this.layout?.racks[index]
    if (!rack) return
    const height = RACK_GEOMETRY.BASE_Y + rack.tiers * RACK_GEOMETRY.TIER_PITCH
    const center = new THREE.Vector3((rack.x0 + rack.x1) / 2, height / 2, rack.z)
    const fov = Math.tan(THREE.MathUtils.degToRad(this.camera.fov / 2))
    const distance = Math.max((rack.x1 - rack.x0 + 0.6) / (2 * fov * this.camera.aspect), height / fov, 1.8)
    this.flyTo(center, center.clone().addScaledVector(new THREE.Vector3(0, 0.25, 1).normalize(), distance))
  }

  fitCamera() {
    if (!this.layout) return
    const { x, y, z } = this.layout.size
    const vfov = (this.camera.fov * Math.PI) / 180
    const hfov = 2 * Math.atan(Math.tan(vfov / 2) * this.camera.aspect)
    const fitW = (x / 2 + 0.5) / Math.tan(hfov / 2)
    const fitH = ((z + y) / 2 + 0.5) / Math.tan(vfov / 2)
    const dist = Math.max(fitW, fitH, 2.8) * 1.06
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

  private pick(e: PointerEvent): number | null {
    if (!this.boxes) return null
    const rect = this.canvas.getBoundingClientRect()
    this.pointer.set(((e.clientX - rect.left) / rect.width) * 2 - 1, -((e.clientY - rect.top) / rect.height) * 2 + 1)
    this.raycaster.setFromCamera(this.pointer, this.camera)
    const hit = this.raycaster.intersectObject(this.boxes, false)[0]
    return hit?.instanceId ?? null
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
    const slot = this.pick(e)
    if (slot === null && this.cb.allowRackZoom) {
      const label = this.raycaster.intersectObjects(this.rackLabels.filter((sprite) => sprite.visible), false)[0]?.object
      if (label) {
        this.focusRack(this.rackLabels.indexOf(label as THREE.Sprite))
        return
      }
    }
    this.cb.onPick(slot)
  }

  private onMove = (e: PointerEvent) => {
    this.hoverQueued = e
  }

  private onLeave = () => {
    this.hoverQueued = null
    this.setHover(null, 0, 0)
  }

  private setHover(index: number | null, x: number, y: number) {
    if (index !== null && this.layout && index * 3 < this.layout.positions.length) {
      this.hoverBox.position.fromArray(this.layout.positions, index * 3)
      this.hoverBox.visible = true
      this.canvas.style.cursor = 'pointer'
    } else {
      this.hoverBox.visible = false
      this.canvas.style.cursor = 'grab'
    }
    if (index !== this.hoverIndex || index !== null) this.cb.onHover(index, x, y)
    this.hoverIndex = index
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
    const frameAt = performance.now()
    const dt = Math.min((frameAt - this.lastFrameAt) / 1000, 0.1)
    this.lastFrameAt = frameAt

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
      for (const s of this.rackLabels) s.visible = this.cb.allowRackZoom || !showRows
    }
    this.controls.update()
    if (this.criticalOutline && !this.reducedMotion.matches) {
      this.criticalOutline.opacity = 0.72 + 0.16 * Math.sin(frameAt / 450)
    }
    this.renderer.render(this.scene, this.camera)
  }

  private clearFarm() {
    this.farm.traverse((o) => {
      const obj = o as THREE.Mesh
      if (obj instanceof THREE.InstancedMesh) obj.dispose()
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

  dispose() {
    this.disposed = true
    this.clearMarkers()
    cancelAnimationFrame(this.frame)
    this.resizeObserver.disconnect()
    this.canvas.removeEventListener('pointerdown', this.onDown)
    this.canvas.removeEventListener('pointerup', this.onUp)
    this.canvas.removeEventListener('pointermove', this.onMove)
    this.canvas.removeEventListener('pointerleave', this.onLeave)
    this.controls.dispose()
    this.clearFarm()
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
