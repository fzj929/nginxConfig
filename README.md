# Nginx Control Deck

面向单机 Nginx 的 Web 管理平台。后端使用 ASP.NET Core / .NET 8，前端使用 Vue 3，数据访问使用 EF Core，默认 SQLite，可切换 MySQL 8.0+。

## 当前实现

- 首次本机初始化、管理员登录、Cookie 会话、CSRF、登录限流和管理网段限制
- Nginx 根目录探测、版本/stream 能力检测、启动、停止、平滑重载和完整重启
- HTTP/HTTPS 服务、静态站点、反向代理、重定向、路径禁用和 WebSocket/SignalR
- HTTP/TCP 后端组、轮询、权重、least_conn 和 ip_hash
- TCP stream 转发
- 默认自签名证书、PEM/CRT/CER + PEM/KEY 导入、服务证书与管理端证书绑定
- 配置预览、`nginx -t`、不可变版本、发布、失败恢复和历史回滚
- 现有 `nginx.conf` 原样版本导入及依赖清单
- access/error 在线日志尾读和审计日志
- Windows Service / systemd 托管与双平台部署脚本

## 本地开发

要求：.NET 8 SDK（更高 SDK 可编译 net8.0）和 Node.js 20+。

```powershell
cd src\NginxManager.Web
npm.cmd install
npm.cmd run build

cd ..\NginxManager.Api
dotnet run
```

浏览器打开 `http://127.0.0.1:5080`。首次初始化只能从本机进行，页面会获取仅 loopback 可访问的一次性引导令牌。初始化需要提供一个真实的 Nginx 根目录。

开发前端热更新：

```powershell
cd src\NginxManager.Web
npm.cmd run dev
```

Vite 将 `/api` 代理到 `http://127.0.0.1:5080`。

## 数据库

默认配置：

```json
{
  "Database": { "Provider": "Sqlite" },
  "ConnectionStrings": { "Sqlite": "Data Source=data/nginx-manager.db" }
}
```

MySQL 8.0+：

```json
{
  "Database": { "Provider": "MySql" },
  "ConnectionStrings": {
    "MySql": "Server=127.0.0.1;Port=3306;Database=nginx_manager;User=nginx_manager;Password=REPLACE_ME"
  }
}
```

生产密码应通过受保护的配置源或环境变量 `ConnectionStrings__MySql` 提供，不要提交到仓库。

## 局域网正式 HTTPS

初始化阶段保持默认 loopback HTTP。导入域名匹配的正式证书并设为管理证书后，配置生产监听：

```json
{
  "Management": {
    "BindAddress": "192.168.1.10",
    "HttpsPort": 5443,
    "CertificatePath": "C:/nginx/cert/manager.pem",
    "CertificateKeyPath": "C:/nginx/cert/manager.key",
    "AllowedNetworks": [ "192.168.1.0/24" ]
  },
  "AllowedHosts": "manager.example.internal;192.168.1.10"
}
```

非 loopback 地址缺少有效证书时，应用会拒绝启动。来源 IP 不在 `AllowedNetworks` 时返回 403。管理 HTTPS 由 Kestrel 提供，不依赖被管理的 Nginx。

## 构建与部署

后端采用 .NET 8 框架依赖发布。Windows 与 Linux 共用同一个发布包，包内不携带 .NET Runtime，也不绑定 CPU 架构。目标主机必须预先安装 **ASP.NET Core 8 Runtime**（仅安装基础 `.NET Runtime` 不足以运行 ASP.NET Core 应用）。

生成跨平台发布包：

```powershell
.\scripts\build.ps1
```

输出目录为 `publish/framework-dependent`。

Windows（管理员 PowerShell）：

```powershell
.\scripts\deploy-windows.ps1 -PackageDirectory .\publish\framework-dependent
```

不传参数时默认使用上述发布目录，并以 `127.0.0.1:5080` 首次启动。配置局域网正式 HTTPS 时可重复运行部署脚本；显式传入的监听、证书和允许网段参数会更新已有的 `appsettings.Production.json`：

```powershell
.\scripts\deploy-windows.ps1 `
  -BindAddress "192.168.1.20" `
  -HttpsPort 5443 `
  -CertificatePath "D:\nginx\cert\manager.pem" `
  -CertificateKeyPath "D:\nginx\cert\manager.key" `
  -AllowedNetworks "192.168.1.0/24"
```

也可以使用 OpenSSL 在目标主机生成带 DNS/IP SAN 的自签名管理证书，并自动配置、重启服务：

```powershell
.\scripts\configure-management-https.ps1 `
  -DnsName "nginx.mybips.com" `
  -IpAddress "192.168.18.232"
```

默认生成到 `C:\Program Files\NginxManager\cert`。每台客户端必须将 `management.crt` 导入“受信任的根证书颁发机构”，并确保局域网 DNS 将域名解析到该主机。私钥不得复制到客户端或提交到 Git。

Linux：

```bash
./scripts/build.sh
sudo ./scripts/deploy-linux.sh ./publish/framework-dependent
```

部署脚本升级时保留 `data` 和 `appsettings.Production.json`。卸载服务默认也保留数据库及配置，避免误删。

## 安全与权限

管理服务账号必须对以下位置拥有所需的最小权限：

- 应用 `data` 目录：读写
- `<Nginx根目录>/conf/nginx-manager*`：读写
- `<Nginx根目录>/cert`：读写，私钥应限制为服务账号和 Nginx 账号可读
- `<Nginx根目录>/logs`：读取；PID/运行所需目录按 Nginx 账号授权
- Nginx 可执行文件：执行

生产环境不要授予管理服务不必要的管理员/root 权限。

## 配置发布约束

保存表单只更新草稿，不改变线上配置。点击“发布当前草稿”后系统才会生成候选配置并执行 `nginx -t`。运行中的实例默认只平滑重载；重载失败时恢复入口并告警，不自动降级为完整重启。

完整需求见 [Nginx-Web管理平台-软件需求规格说明书-v1.0.md](./Nginx-Web管理平台-软件需求规格说明书-v1.0.md)。
