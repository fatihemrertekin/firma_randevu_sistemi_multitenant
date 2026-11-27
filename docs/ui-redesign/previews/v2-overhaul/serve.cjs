const http=require('node:http'),fs=require('node:fs'),path=require('node:path');
const root=path.resolve(__dirname,'../../../..'),prefix='/docs/ui-redesign/previews/v2-overhaul/';
const types={'.html':'text/html; charset=utf-8','.js':'text/javascript; charset=utf-8','.css':'text/css; charset=utf-8','.json':'application/json; charset=utf-8','.png':'image/png','.woff2':'font/woff2','.md':'text/plain; charset=utf-8'};
http.createServer((req,res)=>{
  let url;try{url=decodeURIComponent(new URL(req.url,'http://localhost').pathname)}catch{res.writeHead(400).end();return}
  if(url==='/'){res.writeHead(302,{Location:prefix+'index.html'}).end();return}
  const file=path.resolve(root,'.'+url);
  const normalized='/'+path.relative(root,file).split(path.sep).join('/');
  const allowed=file.startsWith(__dirname+path.sep)||normalized==='/src/Web/src/styles/tokens.css'||/^\/src\/Web\/src\/assets\/fonts\/(onest-ui-tr|bricolage-heading-tr)\.woff2$/.test(normalized);
  if(req.method!=='GET'&&req.method!=='HEAD'||!allowed||!file.startsWith(root+path.sep)){res.writeHead(403).end();return}
  fs.stat(file,(error,stat)=>{
    if(error||!stat.isFile()){res.writeHead(404).end();return}
    res.writeHead(200,{'Content-Type':types[path.extname(file)]||'application/octet-stream','Cache-Control':'no-store','X-Content-Type-Options':'nosniff'});
    if(req.method==='HEAD')res.end();else fs.createReadStream(file).pipe(res);
  });
}).listen(5184,'127.0.0.1',()=>console.log(`Prototype: http://127.0.0.1:5184/ — PID ${process.pid}, stop with Ctrl+C. No APIs; only prototype, token and font files are served.`));
