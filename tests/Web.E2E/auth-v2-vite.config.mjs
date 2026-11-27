import { fileURLToPath } from 'node:url';
import { defineConfig } from '../../src/Web/node_modules/vite/dist/node/index.js';
import react from '../../src/Web/node_modules/@vitejs/plugin-react/dist/index.js';
export default defineConfig({root:fileURLToPath(new URL('../../src/Web/',import.meta.url)),plugins:[react()],server:{host:'127.0.0.1',port:5197,strictPort:true,fs:{allow:[fileURLToPath(new URL('../../',import.meta.url))]},proxy:{'/api':{target:'http://127.0.0.1:8104',changeOrigin:true},'/health':{target:'http://127.0.0.1:8104',changeOrigin:true}}}});
