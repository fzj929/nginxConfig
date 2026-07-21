export class ApiError extends Error {
  constructor(message: string, public status: number, public payload?: unknown) { super(message) }
}

function cookie(name: string) {
  return document.cookie.split('; ').find(row => row.startsWith(`${name}=`))?.split('=').slice(1).join('=')
}

export async function api<T = unknown>(path: string, options: RequestInit = {}): Promise<T> {
  const headers = new Headers(options.headers)
  if (!(options.body instanceof FormData) && options.body && !headers.has('Content-Type')) headers.set('Content-Type', 'application/json')
  if (options.method && !['GET', 'HEAD'].includes(options.method.toUpperCase())) {
    const token = cookie('XSRF-TOKEN')
    if (token) headers.set('X-CSRF-TOKEN', decodeURIComponent(token))
  }
  const response = await fetch(path, { ...options, headers, credentials: 'include' })
  if (response.status === 204) return undefined as T
  const type = response.headers.get('content-type') ?? ''
  const payload = type.includes('json') ? await response.json() : await response.text()
  if (!response.ok) throw new ApiError((payload as { message?: string })?.message ?? `请求失败 (${response.status})`, response.status, payload)
  return payload as T
}

export const json = (method: string, body?: unknown): RequestInit => ({ method, body: body === undefined ? undefined : JSON.stringify(body) })

