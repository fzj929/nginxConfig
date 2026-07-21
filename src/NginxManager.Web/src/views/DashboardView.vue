<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { api, json } from '../api'
type Status={state:string;version?:string;processId?:number;executablePath:string;configPath:string;streamSupported:boolean;configReady:boolean;message?:string}
type Summary={httpServices:number;enabledHttpServices:number;tcpServices:number;upstreamGroups:number;certificates:number;expiringCertificates:number;latestVersion?:{version:string;status:string;createdAt:string}}
const status=ref<Status>(),data=ref<Summary>(),busy=ref(''),error=ref('');let timer=0
const version=computed(()=>status.value?.version?.replace('nginx version: ','')||'—')
async function load(){try{[status.value,data.value]=await Promise.all([api<Status>('/api/system/nginx-status'),api<Summary>('/api/dashboard')])}catch(e){error.value=e instanceof Error?e.message:'加载失败'}}
async function action(name:string){if(busy.value)return;busy.value=name;error.value='';try{await api('/api/system/nginx-action',json('POST',{action:name}));await load()}catch(e){error.value=e instanceof Error?e.message:'操作失败'}finally{busy.value=''}}
function dangerous(message:string,name:string){if(window.confirm(message))action(name)}
onMounted(()=>{load();timer=window.setInterval(load,10000)});onUnmounted(()=>clearInterval(timer))
</script>
<template><div class="page">
 <div class="page-actions"><button class="ghost" :disabled="!!busy||!status?.configReady" @click="action('test')">检测配置</button><button class="secondary" :disabled="!!busy||(status?.state!=='running'&&!status?.configReady)" @click="action(status?.state==='running'?'reload':'start')">{{busy?'执行中…':status?.state==='running'?'平滑重载':'启动 Nginx'}}</button></div>
 <div v-if="error" class="form-error">{{error}}</div>
 <div v-if="status?.state==='stopped'&&!status.configReady" class="form-error">尚无受管配置，请先在“配置发布”页面发布当前草稿，再启动 Nginx。</div>
 <section class="grid grid-4">
  <article class="card metric accent"><small>NGINX STATE</small><strong style="font-size:28px">{{status?.state==='running'?'运行中':status?.state==='stopped'?'已停止':'未配置'}}</strong><footer><span :class="['status',status?.state]">{{status?.state||'unknown'}}</span></footer></article>
  <article class="card metric"><small>HTTP ENTRIES</small><strong>{{data?.enabledHttpServices??'—'}}<i style="font-size:16px;color:var(--muted)"> / {{data?.httpServices??0}}</i></strong><footer>启用服务 / 全部服务</footer></article>
  <article class="card metric"><small>UPSTREAM POOLS</small><strong>{{data?.upstreamGroups??'—'}}</strong><footer>{{data?.tcpServices??0}} 个 TCP 入口</footer></article>
  <article class="card metric"><small>TLS VAULT</small><strong>{{data?.certificates??'—'}}</strong><footer :style="data?.expiringCertificates?'color:var(--amber)':''">{{data?.expiringCertificates??0}} 张将在 30 天内到期</footer></article>
 </section>
 <div class="section-title"><div><span class="eyebrow">RUNTIME IDENTITY</span><h2>受管实例</h2></div><p>每 10 秒刷新</p></div>
 <section class="grid grid-2"><article class="card"><span class="label">VERSION</span><h3>{{version}}</h3><p style="color:var(--muted);font-size:12px;word-break:break-all">{{status?.executablePath||'请前往系统设置配置 Nginx 根目录'}}</p><span :class="['status',status?.streamSupported?'running':'stopped']">STREAM {{status?.streamSupported?'AVAILABLE':'UNAVAILABLE'}}</span></article><article class="card"><span class="label">ACTIVE CONFIG</span><h3>{{data?.latestVersion?.version||'尚无发布版本'}}</h3><p style="color:var(--muted);font-size:12px;word-break:break-all">{{status?.configPath||'—'}}</p><span v-if="data?.latestVersion" :class="['status',data.latestVersion.status]">{{data.latestVersion.status}}</span></article></section>
 <div class="section-title"><div><span class="eyebrow">QUICK OPERATIONS</span><h2>进程控制</h2></div><p>完整重启只会由用户明确触发</p></div>
 <section class="card"><div class="toolbar"><button class="secondary" :disabled="!!busy||!status?.configReady||status?.state==='running'" @click="action('start')">启动</button><button class="ghost" :disabled="!!busy||status?.state!=='running'" @click="action('reload')">平滑重载</button><button class="ghost" :disabled="!!busy||status?.state!=='running'" @click="action('quit')">正常停止</button><button class="danger" :disabled="!!busy||status?.state!=='running'" @click="dangerous('完整重启会短暂中断连接，确认继续？','restart')">完整重启</button><button class="danger" :disabled="!!busy||status?.state!=='running'" @click="dangerous('快速停止会立即中断连接，确认继续？','stop')">快速停止</button></div></section>
</div></template>
