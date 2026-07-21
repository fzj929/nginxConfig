<script setup lang="ts">
import { computed, onMounted, ref } from 'vue'
import { useRoute, useRouter } from 'vue-router'
import { api, json } from './api'
import { refreshSession, session } from './session'
import LoginView from './views/LoginView.vue'

const route = useRoute()
const router = useRouter()
const menuOpen = ref(false)
const title = computed(() => route.meta.title as string ?? 'Nginx Manager')
const eyebrow = computed(() => route.meta.eyebrow as string ?? 'CONTROL DECK')
const nav = [
  ['/', '01', '运行总览'], ['/services', '02', '入口服务'], ['/upstreams', '03', '后端集群'], ['/tcp', '04', 'TCP 转发'],
  ['/certificates', '05', '证书库'], ['/publish', '06', '配置发布'], ['/logs', '07', '实时日志'], ['/settings', '08', '系统设置']
]

onMounted(() => refreshSession().catch(() => { session.ready = true }))
async function logout() { await api('/api/auth/logout', json('POST')); session.authenticated = false; await router.push('/') }
</script>

<template>
  <div v-if="!session.ready" class="boot-screen"><div class="boot-mark">N</div><p>正在建立安全会话</p></div>
  <LoginView v-else-if="!session.authenticated" @authenticated="refreshSession" />
  <div v-else class="shell">
    <aside class="sidebar" :class="{ open: menuOpen }">
      <div class="brand"><div class="brand-mark">N<span>+</span></div><div><strong>CONTROL DECK</strong><small>NGINX MANAGER / 0.1</small></div></div>
      <nav>
        <RouterLink v-for="item in nav" :key="item[0]" :to="item[0]" @click="menuOpen = false">
          <span>{{ item[1] }}</span><b>{{ item[2] }}</b><i></i>
        </RouterLink>
      </nav>
      <div class="sidebar-foot"><span class="pulse-dot"></span><div><b>管理通道在线</b><small>{{ session.userName }}</small></div><button class="icon-btn" title="退出" @click="logout">↗</button></div>
    </aside>
    <main>
      <header class="topbar">
        <button class="mobile-menu" @click="menuOpen = !menuOpen">☰</button>
        <div><span class="eyebrow">{{ eyebrow }}</span><h1>{{ title }}</h1></div>
        <div class="top-meta"><span>{{ new Date().toLocaleDateString('zh-CN', { month: '2-digit', day: '2-digit' }) }}</span><b>LOCAL NODE</b></div>
      </header>
      <div class="view-frame"><RouterView /></div>
    </main>
  </div>
</template>

