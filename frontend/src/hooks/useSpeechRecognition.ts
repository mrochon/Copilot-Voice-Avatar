import { useEffect, useMemo, useRef, useState } from 'react'

type RecognitionAlternative = {
  transcript?: string
}

type RecognitionResult = {
  [index: number]: RecognitionAlternative | undefined
}

type RecognitionEvent = {
  results: RecognitionResult[]
}

type RecognitionErrorEvent = {
  error: string
}

type SpeechRecognitionConstructor = {
  new (): SpeechRecognitionInstance
}

type SpeechRecognitionInstance = {
  lang: string
  interimResults: boolean
  maxAlternatives: number
  start: () => void
  stop: () => void
  abort: () => void
  onresult: ((event: RecognitionEvent) => void) | null
  onerror: ((event: RecognitionErrorEvent) => void) | null
  onend: (() => void) | null
}

type UseSpeechRecognitionResult = {
  supported: boolean
  listening: boolean
  transcript: string
  error?: string
  start: () => void
  stop: () => void
  reset: () => void
}

const DEFAULT_RESULT: UseSpeechRecognitionResult = {
  supported: false,
  listening: false,
  transcript: '',
  error: 'Speech recognition is not supported in this browser.',
  start: () => {},
  stop: () => {},
  reset: () => {}
}

function resolveConstructor(): SpeechRecognitionConstructor | null {
  if (typeof window === 'undefined') {
    return null
  }

  const globalWindow = window as typeof window & {
    SpeechRecognition?: SpeechRecognitionConstructor
    webkitSpeechRecognition?: SpeechRecognitionConstructor
  }

  const candidate = globalWindow.SpeechRecognition ?? globalWindow.webkitSpeechRecognition
  return candidate ?? null
}

export function useSpeechRecognition(onResult?: (transcript: string) => void): UseSpeechRecognitionResult {
  const Recognition = useMemo(resolveConstructor, [])

  const recognitionRef = useRef<SpeechRecognitionInstance | null>(null)
  const [listening, setListening] = useState(false)
  const [transcript, setTranscript] = useState('')
  const [error, setError] = useState<string | undefined>(undefined)

  useEffect(() => {
    if (!Recognition) {
      return
    }

    const instance = new Recognition()
    instance.lang = navigator.language ?? 'en-US'
    instance.interimResults = false
    instance.maxAlternatives = 1

    instance.onresult = (event: RecognitionEvent) => {
      const result = event.results[0]?.[0]?.transcript ?? ''
      setTranscript(result)
      onResult?.(result)
      setListening(false)
    }

    instance.onerror = (event: RecognitionErrorEvent) => {
      setError(event.error)
      setListening(false)
    }

    instance.onend = () => {
      setListening(false)
    }

    recognitionRef.current = instance

    return () => {
      instance.abort()
      recognitionRef.current = null
    }
  }, [Recognition, onResult])

  if (!Recognition) {
    return DEFAULT_RESULT
  }

  const start = () => {
    try {
      recognitionRef.current?.start()
      setError(undefined)
      setListening(true)
    } catch (err) {
      if ((err as Error).name !== 'InvalidStateError') {
        setError((err as Error).message)
      }
    }
  }

  const stop = () => {
    try {
      recognitionRef.current?.stop()
    } catch (err) {
      if ((err as Error).name !== 'InvalidStateError') {
        setError((err as Error).message)
      }
    }
  }

  const reset = () => {
    setTranscript('')
    setError(undefined)
  }

  return {
    supported: true,
    listening,
    transcript,
    error,
    start,
    stop,
    reset
  }
}
