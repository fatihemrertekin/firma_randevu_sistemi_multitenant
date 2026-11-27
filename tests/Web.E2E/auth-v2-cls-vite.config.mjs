import base from './auth-v2-vite.config.mjs';
export default {...base,server:{...base.server,port:6198,proxy:{'/api':{target:'http://127.0.0.1:9105',changeOrigin:true}}}};
