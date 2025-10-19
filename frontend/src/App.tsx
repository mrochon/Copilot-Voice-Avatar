import { useCallback, useEffect, useRef, useState } from 'react'
import { AvatarCanvas } from './components/AvatarCanvas'
import { useSpeechRecognition } from './hooks/useSpeechRecognition'
import type { ActivityDto, MessageRequestPayload, MessageResponse, SpeechSynthesisPayload, SpeechViseme } from './types/api'
import { convertBlobToWavBase64 } from './utils/audio'
import './App.css'

type ChatMessage = {
  id: string
  role: 'user' | 'copilot'
  text: string
  timestamp: string
  activities?: ActivityDto[]
}

type PendingVoiceRecording = {
  base64: string
  contentType: string
}

const API_BASE_URL = (import.meta.env.VITE_API_BASE_URL as string | undefined) ?? ''
const AVATAR_MODEL_URL =
  (import.meta.env.VITE_AVATAR_MODEL_URL as string | undefined) ??
  'https://models.readyplayer.me/64f567c7346cb92a625057f6.glb'

function App() {
  const [conversationId, setConversationId] = useState<string | undefined>(undefined)
  const [messages, setMessages] = useState<ChatMessage[]>([])
  const [input, setInput] = useState('')
  const [isSending, setIsSending] = useState(false)
  const [error, setError] = useState<string | undefined>(undefined)
  const [speechPayload, setSpeechPayload] = useState<SpeechSynthesisPayload | null>(null)
  const [activeViseme, setActiveViseme] = useState<SpeechViseme | null>(null)
  const [isRecording, setIsRecording] = useState(false)
  const recognition = useSpeechRecognition((transcript) => {
    setInput(transcript)
  })

  const mediaRecorderRef = useRef<MediaRecorder | null>(null)
  const voiceRecordingRef = useRef<PendingVoiceRecording | null>(null)
  const audioElementRef = useRef<HTMLAudioElement | null>(null)
  const animationFrameRef = useRef<number>(0)

  useEffect(() => {
    const audio = audioElementRef.current
    if (!audio || !speechPayload) {
      return
    }

    // convert base64 audio payload to playable source
    const binary = Uint8Array.from(atob(speechPayload.audioBase64), (char) => char.charCodeAt(0))
    const blob = new Blob([binary.buffer], { type: speechPayload.contentType ?? 'audio/wav' })
    const objectUrl = URL.createObjectURL(blob)
    audio.src = objectUrl

    const sortedVisemes = [...speechPayload.visemes].sort((a, b) => a.timeSeconds - b.timeSeconds)

    const updateViseme = () => {
      if (!audio || !speechPayload) {
        return
      }

      if (audio.paused || audio.ended) {
        setActiveViseme(null)
        return
      }

      const currentTime = audio.currentTime
      let matchingViseme: SpeechViseme | null = null
      for (const viseme of sortedVisemes) {
        if (viseme.timeSeconds <= currentTime) {
          matchingViseme = viseme
        } else {
          break
        }
      }

      setActiveViseme(matchingViseme)
      animationFrameRef.current = requestAnimationFrame(updateViseme)
    }

    const onEnded = () => {
      setActiveViseme(null)
    }

    audio.addEventListener('ended', onEnded)
    audio.play().catch((err) => {
      console.warn('Failed to autoplay speech audio', err)
    })

    animationFrameRef.current = requestAnimationFrame(updateViseme)

    return () => {
      audio.pause()
      audio.removeEventListener('ended', onEnded)
      cancelAnimationFrame(animationFrameRef.current)
      URL.revokeObjectURL(objectUrl)
    }
  }, [speechPayload])

  const appendMessage = useCallback((message: ChatMessage) => {
    setMessages((prev) => [...prev, message])
  }, [])

  const sendMessage = useCallback(
    async (payloadOverrides?: Partial<MessageRequestPayload> & { displayText?: string }) => {
      if (isSending) {
        return
      }

      const trimmedInput = payloadOverrides?.text ?? input.trim()
      const audioOverride = payloadOverrides?.audioBase64 ?? voiceRecordingRef.current?.base64
      const audioContentType = payloadOverrides?.audioContentType ?? voiceRecordingRef.current?.contentType

      if (!trimmedInput && !audioOverride) {
        return
      }

      setIsSending(true)
      setError(undefined)

      const requestPayload: MessageRequestPayload = {
        conversationId,
        text: trimmedInput || undefined,
        locale: navigator.language ?? 'en-US',
        audioBase64: audioOverride,
        audioContentType
      }

      const userMessage: ChatMessage = {
        id: crypto.randomUUID(),
        role: 'user',
        text: (payloadOverrides?.displayText ?? trimmedInput) || '🎤 Voice message',
        timestamp: new Date().toISOString()
      }
      appendMessage(userMessage)

      try {
        const response = await fetch(`${API_BASE_URL}/api/messages`, {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify(requestPayload)
        })

        if (!response.ok) {
          const body = await response.text()
          throw new Error(body || `Request failed with status ${response.status}`)
        }

        const data = (await response.json()) as MessageResponse
        setConversationId(data.conversationId)

        const assistantMessage: ChatMessage = {
          id: crypto.randomUUID(),
          role: 'copilot',
          text: data.text || '(No text response returned.)',
          timestamp: new Date().toISOString(),
          activities: data.activities
        }
        appendMessage(assistantMessage)
        setSpeechPayload(data.speech ?? null)
      } catch (err) {
        setError((err as Error).message)
      } finally {
        setIsSending(false)
        setInput('')
        voiceRecordingRef.current = null
        recognition.reset()
      }
    },
    [appendMessage, conversationId, input, isSending, recognition]
  )

  const startRecording = useCallback(async () => {
    if (isRecording || !navigator.mediaDevices?.getUserMedia) {
      return
    }

    if (typeof MediaRecorder === 'undefined') {
      setError('Media recording is not supported in this browser.')
      return
    }

    const stream = await navigator.mediaDevices.getUserMedia({ audio: true })

    const supportedMimeType = typeof MediaRecorder !== 'undefined' && typeof MediaRecorder.isTypeSupported === 'function'
      ? ['audio/webm;codecs=opus', 'audio/ogg;codecs=opus'].find((type) => MediaRecorder.isTypeSupported(type)) ?? ''
      : ''

    const recorder = supportedMimeType ? new MediaRecorder(stream, { mimeType: supportedMimeType }) : new MediaRecorder(stream)
    mediaRecorderRef.current = recorder
    const chunks: BlobPart[] = []

    recorder.ondataavailable = (event) => {
      if (event.data.size > 0) {
        chunks.push(event.data)
      }
    }

    recorder.onstop = async () => {
      setIsRecording(false)
      stream.getTracks().forEach((track) => track.stop())

      const blob = new Blob(chunks, { type: recorder.mimeType || 'audio/webm' })

      try {
        const wavBase64 = await convertBlobToWavBase64(blob)
        voiceRecordingRef.current = { base64: wavBase64, contentType: 'audio/wav' }

        if (recognition.transcript) {
          await sendMessage({ text: recognition.transcript, displayText: recognition.transcript })
        } else {
          await sendMessage({ audioBase64: wavBase64, audioContentType: 'audio/wav' })
        }
      } catch (conversionError) {
        console.warn('Falling back to raw audio payload', conversionError)
        voiceRecordingRef.current = null
        setError('Unable to process voice recording. Please try again or type your message instead.')
      }
    }

    recorder.start()
    setIsRecording(true)
    if (recognition.supported) {
      recognition.start()
    }
  }, [recognition, sendMessage, isRecording])

  const stopRecording = useCallback(() => {
    if (!mediaRecorderRef.current) {
      return
    }

    mediaRecorderRef.current.stop()
    mediaRecorderRef.current = null
    if (recognition.supported) {
      recognition.stop()
    }
  }, [recognition])

  const handleSendClick = async () => {
    await sendMessage()
  }

  const handleMicClick = async () => {
    if (isRecording) {
      stopRecording()
    } else {
      try {
        await startRecording()
      } catch (err) {
        setError((err as Error).message)
      }
    }
  }

  const hasMessages = messages.length > 0

  return (
    <div className="app-shell">
      <main className="workspace">
        <section className="chat-panel">
          <header className="panel-header">
            <h1>Copilot Studio Web Chat</h1>
            <p>Ask questions or speak to your copilot. Responses animate through a lip-synced avatar.</p>
          </header>

          <div className="messages" aria-live="polite">
            {hasMessages ? (
              messages.map((message) => (
                <article key={message.id} className={`message message-${message.role}`}>
                  <div className="message-metadata">
                    <span className="message-role">{message.role === 'user' ? 'You' : 'Copilot'}</span>
                    <time dateTime={message.timestamp}>{new Date(message.timestamp).toLocaleTimeString()}</time>
                  </div>
                  <p>{message.text}</p>
                  {message.activities && message.activities.length > 0 && (
                    <details>
                      <summary>View rich content ({message.activities.length})</summary>
                      <pre>{JSON.stringify(message.activities, null, 2)}</pre>
                    </details>
                  )}
                </article>
              ))
            ) : (
              <div className="placeholder">
                <p>Start the conversation with a message or by holding the microphone button.</p>
              </div>
            )}
          </div>

          {error && <div role="alert" className="error-banner">{error}</div>}

          <footer className="composer">
            <textarea
              placeholder="Type your message..."
              value={input}
              onChange={(event) => setInput(event.target.value)}
              disabled={isSending || isRecording}
              rows={3}
            />
            <div className="composer-actions">
              <button
                type="button"
                className={`icon-button ${isRecording ? 'recording' : ''}`}
                onClick={handleMicClick}
                disabled={isSending}
                aria-pressed={isRecording}
                aria-label={isRecording ? 'Stop recording voice message' : 'Record voice message'}
              >
                {isRecording ? '⏹️' : '🎙️'}
              </button>
              <button
                type="button"
                className="send-button"
                onClick={handleSendClick}
                disabled={isSending || (!input.trim() && !voiceRecordingRef.current)}
              >
                {isSending ? 'Sending...' : 'Send'}
              </button>
            </div>
          </footer>
          {!recognition.supported && (
            <p className="hint">
              Browser speech recognition is unavailable. Voice messages will be transcribed server-side using Azure
              Speech.
            </p>
          )}
        </section>

        <section className="avatar-panel">
          <header className="panel-header">
            <h2>Realistic Avatar</h2>
            <p>Lip sync is driven by Azure Speech viseme markers returned with each response.</p>
          </header>
          <div className="avatar-wrapper">
            <AvatarCanvas modelUrl={AVATAR_MODEL_URL} activeViseme={activeViseme} />
          </div>
          <audio ref={audioElementRef} hidden aria-hidden="true" />
        </section>
      </main>
    </div>
  )
}

export default App
