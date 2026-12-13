import vue from '@vitejs/plugin-vue';
import { defineConfig } from 'vite';

export default defineConfig({
  plugins: [vue()],
  server: {
    host: '127.0.0.1',
    allowedHosts: ['192.168.31.250'],
    proxy: { '/api': { target: 'http://127.0.0.1:5080', changeOrigin: true } },
  },
});
