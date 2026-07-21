import { reactive } from 'vue'
import { api } from './api'

export const session = reactive({ initialized: true, authenticated: false, userName: '', ready: false })

export async function refreshSession() {
  const result = await api<{ initialized: boolean; authenticated: boolean; userName?: string }>('/api/auth/status')
  session.initialized = result.initialized
  session.authenticated = result.authenticated
  session.userName = result.userName ?? ''
  session.ready = true
  return result
}

