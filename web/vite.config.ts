import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// Dev: the app runs on Vite and proxies the API and the hub to the .NET server.
// Build: the output goes to the server's wwwroot, which serves it.
export default defineConfig({
  plugins: [react()],
  server: {
    port: 5173,
    proxy: {
      "/api": "http://localhost:5080",
      "/hubs": { target: "http://localhost:5080", ws: true },
    },
  },
  build: {
    outDir: "../src/AiArena.Server/wwwroot",
    emptyOutDir: true,
  },
});
