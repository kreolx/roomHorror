import { defineConfig, loadEnv } from "vite";

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), "");
  const serverOrigin = env.VITE_SERVER_URL || "http://localhost:5000";

  const proxy = {
    "/api": {
      target: serverOrigin,
      changeOrigin: true,
    },
    "/ws": {
      target: serverOrigin,
      changeOrigin: true,
      ws: true,
    },
  };

  return {
    server: {
      host: "0.0.0.0",
      port: 5173,
      proxy,
    },
    preview: {
      host: "0.0.0.0",
      port: 4173,
      proxy,
    },
    build: {
      target: "es2020",
    },
  };
});
