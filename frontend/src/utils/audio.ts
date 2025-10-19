const TARGET_SAMPLE_RATE = 16000

export function blobToBase64(blob: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader()
    reader.onloadend = () => {
      const result = reader.result
      if (typeof result === 'string') {
        const base64 = result.split(',')[1] ?? ''
        resolve(base64)
      } else {
        reject(new Error('Unexpected FileReader result type'))
      }
    }
    reader.onerror = (error) => {
      reject(error)
    }
    reader.readAsDataURL(blob)
  })
}

export async function convertBlobToWavBase64(blob: Blob): Promise<string> {
  if (typeof AudioContext === 'undefined' || typeof OfflineAudioContext === 'undefined') {
    throw new Error('Web Audio API is not supported in this browser.')
  }

  const arrayBuffer = await blob.arrayBuffer()
  const audioContext = new AudioContext()

  try {
    const decodedBuffer = await audioContext.decodeAudioData(arrayBuffer)
    const frameCount = Math.max(1, Math.ceil(decodedBuffer.duration * TARGET_SAMPLE_RATE))

    const offlineContext = new OfflineAudioContext(1, frameCount, TARGET_SAMPLE_RATE)
    const source = offlineContext.createBufferSource()
    source.buffer = decodedBuffer
    source.connect(offlineContext.destination)
    source.start()

    const renderedBuffer = await offlineContext.startRendering()
    const wavBuffer = audioBufferToWav(renderedBuffer)
    return arrayBufferToBase64(wavBuffer)
  } finally {
    if (typeof audioContext.close === 'function') {
      await audioContext.close()
    }
  }
}

function audioBufferToWav(buffer: AudioBuffer): ArrayBuffer {
  const channelData = buffer.getChannelData(0)
  const length = channelData.length
  const bytesPerSample = 2
  const blockAlign = bytesPerSample * 1
  const byteRate = TARGET_SAMPLE_RATE * blockAlign
  const wavBuffer = new ArrayBuffer(44 + length * bytesPerSample)
  const view = new DataView(wavBuffer)

  let offset = 0

  const writeString = (value: string) => {
    for (let i = 0; i < value.length; i++) {
      view.setUint8(offset++, value.charCodeAt(i))
    }
  }

  const writeUint32 = (value: number) => {
    view.setUint32(offset, value, true)
    offset += 4
  }

  const writeUint16 = (value: number) => {
    view.setUint16(offset, value, true)
    offset += 2
  }

  writeString('RIFF')
  writeUint32(36 + length * bytesPerSample)
  writeString('WAVE')
  writeString('fmt ')
  writeUint32(16)
  writeUint16(1)
  writeUint16(1)
  writeUint32(TARGET_SAMPLE_RATE)
  writeUint32(byteRate)
  writeUint16(blockAlign)
  writeUint16(bytesPerSample * 8)
  writeString('data')
  writeUint32(length * bytesPerSample)

  for (let i = 0; i < length; i++) {
    const sample = Math.max(-1, Math.min(1, channelData[i]))
    view.setInt16(offset, sample < 0 ? sample * 0x8000 : sample * 0x7fff, true)
    offset += 2
  }

  return wavBuffer
}

function arrayBufferToBase64(buffer: ArrayBuffer): string {
  const bytes = new Uint8Array(buffer)
  const chunkSize = 8192
  let binary = ''

  for (let i = 0; i < bytes.length; i += chunkSize) {
    const chunk = bytes.subarray(i, i + chunkSize)
    binary += String.fromCharCode(...chunk)
  }

  return btoa(binary)
}
