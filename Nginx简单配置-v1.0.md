_powershell查看日志：_

_Get-Content "H:\04.soft\nginx-1.26.2\logs\access.log" -Wait -Tail 50_

## Nginx常用命令
```bash
%重新加载配置文件
nginx -s reload

%快速关闭nginx
nginx -s stop

%正常停止
nginx -s quit

%检测配置文件正确性
nginx -t

%查看帮助
nginx -h

%查看nginx版本信息
nginx -v

%查看nginx版本信息和编译信息
nginx -V

```

## 1.使用nginx作为web服务器：
```nginx

      location /webui/ {
            root         F:\\10.hardware\\HardwareReleaseTool\\iHR-PublishWebSites;
            #相对路径
            #root .\\html
	    			index  index.html index.htm;
            proxy_set_header   Host             $host;
            proxy_set_header   X-Real-IP        $remote_addr;
            proxy_set_header   X-Forwarded-For  $proxy_add_x_forwarded_for;
        }
```

## 2.使用nginx转发
```nginx

        #指定首页
        location = / {
            rewrite ^/$ /webui/login.html permanent;
        }
        location /api/ {
            proxy_pass   http://localhost:13669/api/;
  					underscores_in_headers on; #为了配合我们的CLIENT_UID,需要配置允许使用_下划线。
            proxy_set_header   Host             $host;
            proxy_set_header   X-Real-IP        $remote_addr;
            proxy_set_header   X-Forwarded-For  $proxy_add_x_forwarded_for;
        }

```

由于自助打印的自助机标识取的是CLIENT_UID，所以可以通过修改头信息，使得服务器获取真实的自助机标识。

```nginx
#将  proxy_set_header   X-Real-IP        $remote_addr;
#改成
proxy_set_header CLIENT_UID $remote_addr;

```

完整的配置文件

```nginx
#user  nobody;
worker_processes  1;

#error_log  logs/error.log;
#error_log  logs/error.log  notice;
#error_log  logs/error.log  info;

#pid        logs/nginx.pid;


events {
    worker_connections  1024;
}


http {
    include       mime.types;
    default_type  application/octet-stream;

    #log_format  main  '$remote_addr - $remote_user [$time_local] "$request" '
    #                  '$status $body_bytes_sent "$http_referer" '
    #                  '"$http_user_agent" "$http_x_forwarded_for"';

    #access_log  logs/access.log  main;

    sendfile        on;
    #tcp_nopush     on;

    #keepalive_timeout  0;
    keepalive_timeout  65;

    #gzip  on;

    server {
        listen       8421;
        server_name  0.0.0.0;
				underscores_in_headers on;

        #charset koi8-r;

        #access_log  logs/host.access.log  main;

        location / {
            proxy_pass   http://localhost:9306;
            proxy_set_header   Host             $host;
            proxy_set_header   X-Real-IP        $remote_addr;
            proxy_set_header   X-Forwarded-For  $proxy_add_x_forwarded_for;
        }

        #error_page  404              /404.html;

        # redirect server error pages to the static page /50x.html
        #
        error_page   500 502 503 504  /50x.html;
        location = /50x.html {
            root   html;
        }
    }
}
```

## 3.使用nginx转https访问
```nginx
    server {
        listen       443 ssl;
        server_name  files.mybips.com;

        ssl_certificate      ../cert/files.mybips.com.pem;
        ssl_certificate_key  ../cert/files.mybips.com.key;

        ssl_session_cache    shared:SSL:1m;
        ssl_session_timeout  5m;

        ssl_ciphers  HIGH:!aNULL:!MD5;
        ssl_prefer_server_ciphers  on;

	     client_max_body_size 2000M;

        location = / {
            rewrite ^/$ /files/index.html permanent;
        }

        location / {
            proxy_pass   http://localhost:8082/;
  	    proxy_set_header X-Forwarded-Proto $scheme;  # 设置原始协议（http 或 https）
            proxy_set_header   Host             $host;
            proxy_set_header   X-Real-IP        $remote_addr;
            proxy_set_header   X-Forwarded-For  $proxy_add_x_forwarded_for;
            root   html;
            index  index.html index.htm;
        }
    }
```

完整的配置信息

```nginx
#user  nobody;
worker_processes  1;
 
#error_log  logs/error.log;
#error_log  logs/error.log  notice;
#error_log  logs/error.log  info;
 
#pid        logs/nginx.pid;
 
 
events {
    worker_connections  1024;
}
 
 
http {
    include       mime.types;
    default_type  application/octet-stream;
 
    #log_format  main  '$remote_addr - $remote_user [$time_local] "$request" '
    #                  '$status $body_bytes_sent "$http_referer" '
    #                  '"$http_user_agent" "$http_x_forwarded_for"';
 
    #access_log  logs/access.log  main;
 
    sendfile        on;
    #tcp_nopush     on;
 
    #keepalive_timeout  0;
    keepalive_timeout  65;
 
    #gzip  on;
 
 
    # HTTPS server
    #
    server {
        listen       443 ssl;
        server_name  files.mybips.com;

        ssl_certificate      ../cert/files.mybips.com.pem;
        ssl_certificate_key  ../cert/files.mybips.com.key;

        ssl_session_cache    shared:SSL:1m;
        ssl_session_timeout  5m;

        ssl_ciphers  HIGH:!aNULL:!MD5;
        ssl_prefer_server_ciphers  on;

	     client_max_body_size 2000M;

        location = / {
            rewrite ^/$ /files/index.html permanent;
        }

        location / {
            proxy_pass   http://localhost:8082/;
  	    proxy_set_header X-Forwarded-Proto $scheme;  # 设置原始协议（http 或 https）
            proxy_set_header   Host             $host;
            proxy_set_header   X-Real-IP        $remote_addr;
            proxy_set_header   X-Forwarded-For  $proxy_add_x_forwarded_for;
            root   html;
            index  index.html index.htm;
        }
    }
 
}
```

上述配置如果需要将http的请求转成https，则在server下再添加一个server

```nginx
server {
  listen 80;
  server_name accountbook.fengzhengjin.cn;
  #将请求转成https
  rewrite ^(.*)$ https://$host$1 permanent;
}
```

## 4.使用nginx做负载均衡
```nginx

    upstream backserver {
    	server 192.168.18.221:80;
    	server 192.168.18.222:80;
    }

    server {
        listen       80;
        server_name  0.0.0.0;
  			underscores_in_headers on; #为了配合我们的CLIENT_UID,需要配置允许使用_下划线。

        #charset koi8-r;

        #access_log  logs/host.access.log  main;

        location / {
            proxy_connect_timeout 3s;
            proxy_send_timeout 300s;
            proxy_read_timeout 300s;
            proxy_pass http://backserver;
            root   html;
            index  index.html index.htm;
        }

        #error_page  404              /404.html;

        # redirect server error pages to the static page /50x.html
        #
        error_page   500 502 503 504  /50x.html;
        location = /50x.html {
            root   html;
        }
    }
```

## 5.白名单设置
```nginx

    server {
        listen       8421;
        server_name  0.0.0.0;
				underscores_in_headers on;
  
  			#设置白名单，只允许本机和ip为192.168.18.90的主机访问
        allow 192.168.18.90;
        allow 127.0.0.1;
        deny all;

        #charset koi8-r;

        #access_log  logs/host.access.log  main;

        location / {
            proxy_pass   http://localhost:9306;
            proxy_set_header   Host             $host;
            proxy_set_header   X-Real-IP        $remote_addr;
            proxy_set_header   X-Forwarded-For  $proxy_add_x_forwarded_for;
        }

        #error_page  404              /404.html;

        # redirect server error pages to the static page /50x.html
        #
        error_page   500 502 503 504  /50x.html;
        location = /50x.html {
            root   html;
        }
    }
```

## 6.修改默认安全配置
[https://wiki.owasp.org/index.php/SCG_WS_nginx](https://wiki.owasp.org/index.php/SCG_WS_nginx)

## 7.设置SSL版本信息
<!-- 这是一张图片，ocr 内容为：NGINX.CONF - NOTEPAD HELP FILE EDIT FORMAT VIEW SENDFILE ON; #TCP NOPUSH ON; #表示该页面可以在相同域名页面的FRAME中展示 ADD HEADER X-FRAME-OPTIONS SAMEORIGIN; #在某些浏览器上禁用内容类型嗅探. ADD HEADER X-CONTENT-TYPE-OPTIONS NOSNIFF; #此标头启用跨站点脚本(XSS)过滤器 ADD HEADER X-XSS-PROTECTION "1; MODE-BLOCK"; #这将强制HTTP浏览进入HTTPS并避免SSL剥离攻击 ADD HEADER STRICT-TRANSPORT-SECURITY"MAX-AGE-3153600; INCLUDESUBDOMAINS;"; ; #KEEPALIVE TIMEOUT 65; KEEPALIVE TIMEOUT #GZIP ON; SERVER_TOKENS OFF; # HTTPS SERVER # SERVER 443 SSL; LISTEN 0.0.0.0; SERVER NAME _IN_HEADERS ON; UNDERSCORES #SS1 CERT.PEM; CERTIFICATE PROTOCOLS TLSV1.2; SS1 D:/NGINX-1.20.1/CONF/CERT/GIENTECH.COM_WITH_CHAIN.CRT; SSL_CERTIFICATE D://NGINX-1.20.1/CONF/CERT/GIENTECH.COM_SERVER.KEY; SSL_CERTIFICATE_KEY SHARED:SSL:1M; SSL_SESSION CACHE 5M; SSL_SESSION_TIMEOUT SSL_CIPHERS HIGH:!ANULL:!MD5; SSL_PREFER_SERVER_CIPHERS ON; LOCATION / HTTP://127.0.0.1:8001; PROXY_PASS $HOST; HOST PROXY_SET_HEADER $REMOTE_ADDR; X-REAL-IP ET HEADER PROXY_SET $PROXY_ADD_X_FORWARDED_FOR; X-FORWARDED-FOR PROXY_SET_HEADER -->
![](https://cdn.nlark.com/yuque/0/2023/png/12945841/1677468205184-4518a705-53fa-4489-b205-1aac1ec48b6b.png)

## 8.禁用某个地址
```plain

	location /api/ADH815/BoardScan { 
	    return 401; 
	}
```

# 9.Nginx支持SignalR
```nginx

#user  nobody;
worker_processes  1;

#error_log  logs/error.log;
#error_log  logs/error.log  notice;
#error_log  logs/error.log  info;

#pid        logs/nginx.pid;


events {
  worker_connections  1024;
}


http {
  #
  server_names_hash_bucket_size 64;

  include       mime.types;
  default_type  application/octet-stream;

  #log_format  main  '$remote_addr - $remote_user [$time_local] "$request" '
  #                  '$status $body_bytes_sent "$http_referer" '
  #                  '"$http_user_agent" "$http_x_forwarded_for"';

  #access_log  logs/access.log  main;

  sendfile        on;
  #tcp_nopush     on;

  #keepalive_timeout  0;
  keepalive_timeout  65;

  #gzip  on;

  server {
    listen       443 ssl;
    server_name  chat.fengzhengjin.cn;

    #ssl_certificate      cert.pem;
    ssl_certificate      ./csr/chat.fengzhengjin.cn_nginx/chat.fengzhengjin.cn_bundle.pem;
    ssl_certificate_key  ./csr/chat.fengzhengjin.cn_nginx/chat.fengzhengjin.cn.key;

    ssl_session_cache    shared:SSL:1m;
    ssl_session_timeout  5m;

    ssl_ciphers ECDHE-RSA-AES128-GCM-SHA256:ECDHE:ECDH:AES:HIGH:!NULL:!aNULL:!MD5:!ADH:!RC4;
    ssl_protocols TLSv1 TLSv1.1 TLSv1.2;
    ssl_prefer_server_ciphers on;

    #ssl_ciphers  HIGH:!aNULL:!MD5;
    #ssl_prefer_server_ciphers  on;

    location / {
      proxy_pass   http://localhost:5000/;
      #使之支持websocket
      proxy_http_version 1.1;
      proxy_set_header Upgrade $http_upgrade;
      proxy_set_header Connection "upgrade";
      #end
      index index.html;
      proxy_set_header   Host             $host;
      proxy_set_header   X-Real-IP        $remote_addr;
      proxy_set_header   X-Forwarded-For  $proxy_add_x_forwarded_for;
    }
  }
}
```

```nginx
server {
  listen       443 ssl;
  server_name  chat.mybips.com;

  ssl_certificate      ../cert/chat.mybips.com.pem;
  ssl_certificate_key  ../cert/chat.mybips.com.key;

  ssl_session_cache    shared:SSL:1m;
  ssl_session_timeout  5m;

  ssl_ciphers  HIGH:!aNULL:!MD5;
  ssl_prefer_server_ciphers  on;

  client_max_body_size 2000M;


  # WebSocket 相关配置
  proxy_http_version 1.1;
  proxy_set_header Upgrade $http_upgrade;
  proxy_set_header Connection "upgrade";
  proxy_set_header Host $host;
  proxy_set_header X-Real-IP $remote_addr;
  proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
  proxy_set_header X-Forwarded-Proto $scheme;

  # WebSocket代理转发


  location / {
    proxy_pass   http://localhost:1443;
  }
}
```

# 10.实现TCP转发
```nginx

#user  nobody;
worker_processes  4;

#error_log  logs/error.log;
#error_log  logs/error.log  notice;
#error_log  logs/error.log  info;

#pid        logs/nginx.pid;


events {
  worker_connections  1024;
}


stream {
  upstream rabbitmq {
    server 192.168.0.87:9004 weight=1;
    server 120.79.42.59:8081 weight=1;
  }
  server {
    listen 9004;
    proxy_pass rabbitmq;
  }
}
```

# 11.后台获取前端是https还是http请求
```nginx
    server {
        listen       443 ssl;
        server_name  files.mybips.com;

        ssl_certificate      ../cert/files.mybips.com.pem;
        ssl_certificate_key  ../cert/files.mybips.com.key;

        ssl_session_cache    shared:SSL:1m;
        ssl_session_timeout  5m;

        ssl_ciphers  HIGH:!aNULL:!MD5;
        ssl_prefer_server_ciphers  on;

	client_max_body_size 2000M;

        location = / {
            rewrite ^/$ /files/index.html permanent;
        }

        location / {
            proxy_pass   http://localhost:8082/;
      	    proxy_set_header X-Forwarded-Proto $scheme;  # 设置原始协议（http 或 https）
            proxy_set_header   Host             $host;
            proxy_set_header   X-Real-IP        $remote_addr;
            proxy_set_header   X-Forwarded-For  $proxy_add_x_forwarded_for;
            root   html;
            index  index.html index.htm;
        }
    }
```

```csharp
string createUrl(string f)
{
    // 获取 X-Forwarded-Proto 头部的值
    string protocol = Request.Headers["X-Forwarded-Proto"];
    var scheme = this.Request.Scheme;
    Console.WriteLine($"protocol:{protocol}");
    if (protocol == "https")
    {
        scheme = protocol;
    }
    Console.WriteLine($"scheme:{scheme}");
    var host = string.Format("{0}://{1}", protocol, this.Request.Host.ToString());
    var url = string.Format("{0}/files/{1}", host, f);// System.Net.WebUtility.UrlEncode(f));
    return url;
}
```

# 12.https转http请求
接口是https接口，由于某些原因客户端发请求只能是http，此时可以用nginx转发。

```json

    server {
        listen       80;
        #客户端发起http请求
        server_name  files.mybips.com;

        error_page   500 502 503 504  /50x.html;
        location = /50x.html {
            root   html;
        }
 
        location / {
            # 服务端是https的接口
            proxy_pass   https://1.12.218.7:443;
      			proxy_set_header Host $host;
      			proxy_set_header X-Real-IP $remote_addr;
      			proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
      			proxy_set_header X-Forwarded-Proto $scheme;
      			proxy_redirect off;  # 禁止跳转
        }

    }
```

