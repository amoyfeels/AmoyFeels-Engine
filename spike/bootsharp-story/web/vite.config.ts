import { defineConfig } from "vite";

export default defineConfig({
  optimizeDeps: { exclude: ["story-wasm"] },
  build: { target: "esnext" },
  server: { fs: { allow: [".."] } }
});
