export interface SpeechViseme {
  id: number
  timeSeconds: number
  durationSeconds: number
}

export interface SpeechSynthesisPayload {
  audioBase64: string
  contentType: string
  visemes: SpeechViseme[]
}

export interface AttachmentDto {
  contentType: string
  content: unknown
}

export interface ActivityDto {
  id: string
  type: string
  from?: string
  text?: string | null
  attachments: AttachmentDto[]
}

export interface MessageResponse {
  conversationId: string
  text: string
  activities: ActivityDto[]
  speech?: SpeechSynthesisPayload | null
}

export interface MessageRequestPayload {
  conversationId?: string
  text?: string
  locale?: string
  audioContentType?: string
  audioBase64?: string
}
