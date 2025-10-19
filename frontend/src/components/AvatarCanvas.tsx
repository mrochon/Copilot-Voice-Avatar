import { Environment, OrbitControls, Stage, useGLTF } from '@react-three/drei'
import { Canvas, useFrame } from '@react-three/fiber'
import { Component, type ReactNode, Suspense, useMemo } from 'react'
import * as THREE from 'three'
import type { SpeechViseme } from '../types/api'

const VIEME_MORPH_TARGETS: Record<number, string> = {
  0: 'viseme_sil',
  1: 'viseme_PP',
  2: 'viseme_AA',
  3: 'viseme_AH',
  4: 'viseme_EY',
  5: 'viseme_ER',
  6: 'viseme_IH',
  7: 'viseme_IY',
  8: 'viseme_UH',
  9: 'viseme_UW',
  10: 'viseme_Y',
  11: 'viseme_W',
  12: 'viseme_R',
  13: 'viseme_L',
  14: 'viseme_S',
  15: 'viseme_TH',
  16: 'viseme_F',
  17: 'viseme_D',
  18: 'viseme_T',
  19: 'viseme_K',
  20: 'viseme_CH',
  21: 'viseme_SH'
}

interface AvatarCanvasProps {
  modelUrl: string
  activeViseme: SpeechViseme | null
}

export function AvatarCanvas({ modelUrl, activeViseme }: AvatarCanvasProps) {
  const { supportsWebGL } = useWebGLCapability()

  if (!supportsWebGL) {
    return (
      <div className="avatar-fallback" role="status">
        <p>Interactive avatar requires WebGL, which is unavailable in this browser or device.</p>
      </div>
    )
  }

  return (
    <AvatarErrorBoundary>
      <Canvas className="avatar-canvas" camera={{ position: [0, 1.5, 2.6], fov: 30 }}>
        <ambientLight intensity={0.4} />
        <directionalLight position={[5, 5, 5]} intensity={1.1} castShadow />
        <Suspense fallback={null}>
          <Stage environment={null} intensity={0.4} preset="portrait" shadows>
            <AvatarModel modelUrl={modelUrl} activeViseme={activeViseme} />
          </Stage>
          <Environment preset="studio" />
        </Suspense>
        <OrbitControls enablePan={false} enableZoom={false} minPolarAngle={Math.PI / 2.4} maxPolarAngle={Math.PI / 2.4} />
      </Canvas>
    </AvatarErrorBoundary>
  )
}

interface AvatarModelProps {
  modelUrl: string
  activeViseme: SpeechViseme | null
}

function AvatarModel({ modelUrl, activeViseme }: AvatarModelProps) {
  const gltf = useGLTF(modelUrl)
  const scene = useMemo(() => gltf.scene.clone(true), [gltf.scene])
  const skinnedMeshes = useMemo(() => {
    const meshes: THREE.SkinnedMesh[] = []
    scene.traverse((child) => {
      if ((child as THREE.SkinnedMesh).isSkinnedMesh) {
        meshes.push(child as THREE.SkinnedMesh)
      }
    })
    return meshes
  }, [scene])

  useFrame(() => {
    skinnedMeshes.forEach((mesh) => {
      const influences = mesh.morphTargetInfluences
      const dictionary = mesh.morphTargetDictionary ?? {}
      if (!influences || !dictionary) {
        return
      }

      // decay all influences for smooth transitions
      for (let i = 0; i < influences.length; i += 1) {
        influences[i] *= 0.9
      }

      if (!activeViseme) {
        return
      }

      const targetName = VIEME_MORPH_TARGETS[activeViseme.id]
      if (!targetName) {
        return
      }

      const index = dictionary[targetName]
      if (index === undefined) {
        return
      }

      influences[index] = Math.min(1, influences[index] + 0.4)
    })
  })

  return <primitive object={scene} dispose={null} position={[0, -1.1, 0]} />
}

export type { SpeechViseme }

function useWebGLCapability() {
  const supportsWebGL = useMemo(() => {
    try {
      if (typeof document === 'undefined') {
        return true
      }
      const canvas = document.createElement('canvas')
      const gl = canvas.getContext('webgl2') ?? canvas.getContext('webgl')
      return Boolean(gl)
    } catch {
      return false
    }
  }, [])

  return { supportsWebGL }
}

interface AvatarErrorBoundaryProps {
  children: ReactNode
}

class AvatarErrorBoundary extends Component<AvatarErrorBoundaryProps, { hasError: boolean }> {
  constructor(props: AvatarErrorBoundaryProps) {
    super(props)
    this.state = { hasError: false }
  }

  static getDerivedStateFromError(): { hasError: boolean } {
    return { hasError: true }
  }

  componentDidCatch(error: unknown) {
    console.error('Avatar rendering failed', error)
  }

  render() {
    if (this.state.hasError) {
      return (
        <div className="avatar-fallback" role="alert">
          <p>Unable to load the 3D avatar right now. The conversation features remain available.</p>
        </div>
      )
    }

    return this.props.children
  }
}
