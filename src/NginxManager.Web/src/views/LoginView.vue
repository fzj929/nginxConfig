<script setup lang="ts">
import { onMounted, reactive, ref } from 'vue'
import { api, json } from '../api'
import { session } from '../session'

const emit = defineEmits<{ authenticated: [] }>()
const busy = ref(false); const error = ref(''); const token = ref('')
const login = reactive({ userName: 'admin', password: '' })
const setup = reactive({ userName: 'admin', password: '', nginxRoot: '' })
onMounted(async () => { if (!session.initialized) token.value = (await api<{token:string}>('/api/auth/bootstrap-token')).token })
async function submit() {
  busy.value = true; error.value = ''
  try {
    if (session.initialized) await api('/api/auth/login', json('POST', login))
    else await api('/api/auth/initialize', { ...json('POST', setup), headers: { 'X-Bootstrap-Token': token.value } })
    emit('authenticated')
  } catch (e) { error.value = e instanceof Error ? e.message : '操作失败' } finally { busy.value = false }
}
</script>

<template>
  <div class="auth-page">
    <section class="auth-story">
      <div class="auth-index">NGX / 01</div>
      <h1>把复杂留在<br><em>配置之后。</em></h1>
      <p>一个入口，管理服务、证书、流量和每次变更。发布前验证，失败即回退。</p>
      <div class="signal-line"><span></span><b>LOCAL-FIRST · VERSIONED · SAFE</b></div>
    </section>
    <section class="auth-panel">
      <div class="auth-card">
        <span class="eyebrow">{{ session.initialized ? 'SECURE SIGN IN' : 'FIRST RUN' }}</span>
        <h2>{{ session.initialized ? '欢迎回来' : '初始化控制台' }}</h2>
        <p>{{ session.initialized ? '使用管理员凭据继续。' : '初始化仅允许从本机完成。' }}</p>
        <form @submit.prevent="submit">
          <template v-if="session.initialized">
            <label>管理员账号<input v-model.trim="login.userName" autocomplete="username" required /></label>
            <label>密码<input v-model="login.password" type="password" autocomplete="current-password" required /></label>
          </template>
          <template v-else>
            <label>管理员账号<input v-model.trim="setup.userName" autocomplete="username" required /></label>
            <label>密码<input v-model="setup.password" type="password" autocomplete="new-password" required /></label>
            <label>Nginx 根目录<input v-model.trim="setup.nginxRoot" placeholder="C:\nginx 或 /opt/nginx" required /></label>
          </template>
          <div v-if="error" class="form-error">{{ error }}</div>
          <button class="primary wide" :disabled="busy">{{ busy ? '正在验证…' : (session.initialized ? '进入控制台' : '完成初始化') }} <span>→</span></button>
        </form>
      </div>
    </section>
  </div>
</template>
