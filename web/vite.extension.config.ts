import { defineConfig } from "vite";
import react from "@vitejs/plugin-react";

// Twitch extension: the overlay page and its assets, with relative paths (Twitch serves
// them from its own CDN folder). The server's address comes from .env.extension.
// npm run build:extension  ->  dist-extension/ and ai-arena-extension.zip to upload to Twitch.
export default defineConfig({
  plugins: [react()],
  base: "./",
  build: {
    outDir: "dist-extension",
    emptyOutDir: true,
    // Twitch's default page names: overlay on the video, panel under it, component beside
    // it, and the mobile view.
    rollupOptions: { input: ["video_overlay.html", "panel.html", "video_component.html", "mobile.html"] },
  },
});
