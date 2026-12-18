import { defineConfig, loadEnv } from "vite";
import react from "@vitejs/plugin-react";

export default defineConfig(({ mode }) => ({
  plugins: [react()],
  // One proxy definition for both servers. `vite preview` serves the production build,
  // and without this it served a dashboard that could not reach the API at all -- so
  // the only thing ever exercised locally was the development build, which is not the
  // artefact that gets deployed.
  server: {
    port: 5173,
    // The API is reached through this proxy in development so the browser sees one
    // origin. It is not a convenience: with a same-origin API the token never has to
    // survive a cross-origin preflight, and a CORS misconfiguration cannot silently
    // become the thing that makes the dashboard work.
    proxy: {
      "/api": {
        target: loadEnv(mode, process.cwd(), "VOX_").VOX_API_URL ?? "http://127.0.0.1:8081",
        changeOrigin: true,
      },
      // The recommendation microservice is a separate deployable with its own port.
      // The prefix is stripped on the way through, so the service sees the paths its
      // own contract documents rather than ones invented by this proxy.
      "/rec": {
        target: loadEnv(mode, process.cwd(), "VOX_").VOX_RECOMMENDER_URL ?? "http://127.0.0.1:8082",
        changeOrigin: true,
        rewrite: (path) => path.replace(/^\/rec/, ""),
      },
    },
  },
  preview: {
    port: 5190,
    proxy: {
      "/api": {
        target: loadEnv(mode, process.cwd(), "VOX_").VOX_API_URL ?? "http://127.0.0.1:8081",
        changeOrigin: true,
      },
      "/rec": {
        target: loadEnv(mode, process.cwd(), "VOX_").VOX_RECOMMENDER_URL ?? "http://127.0.0.1:8082",
        changeOrigin: true,
        rewrite: (path) => path.replace(/^\/rec/, ""),
      },
    },
  },
}));
