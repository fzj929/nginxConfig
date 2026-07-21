import { createApp } from 'vue'
import { createRouter, createWebHistory } from 'vue-router'
import App from './App.vue'
import DashboardView from './views/DashboardView.vue'
import ServicesView from './views/ServicesView.vue'
import UpstreamsView from './views/UpstreamsView.vue'
import TcpView from './views/TcpView.vue'
import CertificatesView from './views/CertificatesView.vue'
import PublishView from './views/PublishView.vue'
import LogsView from './views/LogsView.vue'
import SettingsView from './views/SettingsView.vue'
import './styles.css'
import './modal-fixes.css'

const router = createRouter({ history: createWebHistory(), routes: [
  { path: '/', component: DashboardView, meta: { title: '运行总览', eyebrow: 'CONTROL DECK' } },
  { path: '/services', component: ServicesView, meta: { title: '入口服务', eyebrow: 'HTTP / HTTPS' } },
  { path: '/upstreams', component: UpstreamsView, meta: { title: '后端集群', eyebrow: 'LOAD BALANCING' } },
  { path: '/tcp', component: TcpView, meta: { title: 'TCP 转发', eyebrow: 'STREAM' } },
  { path: '/certificates', component: CertificatesView, meta: { title: '证书库', eyebrow: 'TLS VAULT' } },
  { path: '/publish', component: PublishView, meta: { title: '配置发布', eyebrow: 'VERSION CONTROL' } },
  { path: '/logs', component: LogsView, meta: { title: '实时日志', eyebrow: 'OBSERVABILITY' } },
  { path: '/settings', component: SettingsView, meta: { title: '系统设置', eyebrow: 'RUNTIME' } }
] })

createApp(App).use(router).mount('#app')
