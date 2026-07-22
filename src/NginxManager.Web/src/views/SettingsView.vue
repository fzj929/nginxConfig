<script setup lang="ts">
import{onMounted,reactive,ref}from'vue';import{api,json}from'../api';const settings=reactive<any>({}),status=ref<any>(),audits=ref<any[]>([]),root=ref(''),error=ref(''),message=ref(''),busy=ref(false)
async function load(){const[s,st,a]=await Promise.all([api<any>('/api/system/settings'),api('/api/system/nginx-status'),api<any[]>('/api/system/audits?take=100')]);Object.assign(settings,s);root.value=s.nginxRoot;status.value=st;audits.value=a}async function saveRoot(){busy.value=true;try{const r=await api<any>('/api/system/nginx-root',json('PUT',{nginxRoot:root.value}));Object.assign(settings,r);message.value='Nginx 根目录验证通过。'}catch(e){error.value=e instanceof Error?e.message:'保存失败'}finally{busy.value=false}}onMounted(()=>load().catch(e=>error.value=e.message))
</script>
<template><div class="page"><section class="grid grid-2"><article class="card accent"><span class="eyebrow">MANAGED INSTANCE</span><h2>Nginx 根目录</h2><p style="color:var(--muted)">所有命令固定绑定该目录下的可执行文件、配置入口和 PID。</p><form @submit.prevent="saveRoot"><label>绝对路径<input v-model.trim="root" placeholder="C:\nginx 或 /opt/nginx" required></label><div v-if="error" class="form-error" style="margin-top:12px">{{error}}</div><div v-if="message" class="notice" style="margin-top:12px">{{message}}</div><button class="primary" style="margin-top:16px" :disabled="busy">验证并保存</button></form></article><article class="card"><span class="eyebrow">RUNTIME PATHS</span><h2>实例身份</h2><dl style="display:grid;grid-template-columns:110px 1fr;gap:12px;font-size:12px"><dt class="label">状态</dt><dd><span :class="['status',status?.state]">{{status?.state}}</span></dd><dt class="label">可执行文件</dt><dd style="word-break:break-all">{{settings.executablePath||'—'}}</dd><dt class="label">配置入口</dt><dd style="word-break:break-all">{{settings.mainConfigPath||'—'}}</dd><dt class="label">PID</dt><dd>{{settings.pidPath||'—'}}</dd><dt class="label">错误日志</dt><dd>{{settings.errorLogPath||'—'}}</dd></dl></article></section>
<div class="section-title"><div><span class="eyebrow">SECURITY BASELINE</span><h2>局域网管理 HTTPS</h2></div><p>更改监听配置后需重启管理服务</p></div><section class="card"><div class="notice">管理入口使用 Kestrel 原生 PFX 证书配置，不再限制客户端来源网段。请通过防火墙和登录认证控制访问。</div><pre class="code" style="margin-top:16px;max-height:220px">"Kestrel": {
  "Endpoints": {
    "Https": {
      "Url": "https://*:5443",
      "Certificate": {
        "Path": "cert/management.pfx",
        "Password": "PFX password"
      }
    }
  }
}</pre></section>
<div class="section-title"><div><span class="eyebrow">AUDIT TRAIL</span><h2>最近操作</h2></div><p>100 条</p></div><div class="table-wrap"><table><thead><tr><th>时间</th><th>用户</th><th>动作</th><th>对象</th><th>结果</th><th>来源</th></tr></thead><tbody><tr v-for="a in audits" :key="a.id"><td>{{new Date(a.createdAt).toLocaleString()}}</td><td>{{a.userName}}</td><td>{{a.action}}</td><td>{{a.objectType}} / {{a.objectId}}</td><td><span :class="['status',a.result==='success'?'running':'failed']">{{a.result}}</span></td><td>{{a.sourceIp}}</td></tr></tbody></table></div></div></template>
