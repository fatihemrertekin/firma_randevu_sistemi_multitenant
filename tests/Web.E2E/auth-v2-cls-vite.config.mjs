import base from './auth-v2-vite.config.mjs';
export default {...base,server:{...base.server,port:5198,proxy:{'/api':{target:'http://127.0.0.1:8105',changeOrigin:true}}}};
