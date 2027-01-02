import { defineConfig, loadEnv } from "vite";
import react from "@vitejs/plugin-react";

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), "VOX_");
  const coreApi = { target: env.VOX_API_URL ?? "http://127.0.0.1:8081", changeOrigin: true };

  // The APIs are reached through this proxy in development so the browser sees one
  // origin. It is not a convenience: with a same-origin API the token never has to
  // survive a cross-origin preflight, and a CORS misconfiguration cannot silently
  // become the thing that makes the dashboard work.
  //
  // One definition for both servers. `vite preview` serves the production build, and
  // without this it could not reach the API at all.
  const proxy = {
    "/api": coreApi,
    // The public pages, which the dashboard links to on its own origin.
    "/id/": coreApi,
    "/vocab": coreApi,
    // The recommendation microservice is a separate deployable with its own port.
    // The prefix is stripped on the way through, so the service sees the paths its
    // own contract documents rather than ones invented by this proxy.
    "/rec": {
      target: env.VOX_RECOMMENDER_URL ?? "http://127.0.0.1:8082",
      changeOrigin: true,
      rewrite: (path: string) => path.replace(/^\/rec/, ""),
    },
  };

  return {
    plugins: [react()],
    server: { port: 5173, proxy },
    preview: { port: 5190, proxy },
  };
});
