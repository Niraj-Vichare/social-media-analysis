import { fileURLToPath, URL } from "node:url";
import { defineConfig, loadEnv } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";

// Dev proxy mirrors the gateway routes (TARGET_SPEC §1) so the app stays same-origin in development:
// the SameSite=Strict, Path=/api/auth refresh cookie then works exactly as behind nginx.
// changeOrigin stays false so the backend sees the browser's localhost host (cookie Secure is omitted only there).
function gatewayProxy(env) {
  const creator = env.VITE_DEV_CREATOR_URL || "http://localhost:5101";
  const comment = env.VITE_DEV_COMMENT_URL || "http://localhost:5201";
  const to = (target) => ({ target, changeOrigin: false });
  return {
    "^/api/auth/": to(creator),
    "^/api/me(/|$)": to(creator),
    "^/api/creator/": to(creator),
    "^/\\.well-known/": to(creator),
    "^/api/comments(/|$)": to(comment),
    "^/api/moderation/": to(comment),
    "^/api/spam/": to(comment),
    "^/api/analytics/": to(comment),
  };
}

export default defineConfig(({ mode }) => {
  const env = loadEnv(mode, process.cwd(), "VITE_DEV_");
  return {
    plugins: [react(), tailwindcss()],
    resolve: {
      alias: { "@": fileURLToPath(new URL("./src", import.meta.url)) },
    },
    server: { proxy: gatewayProxy(env) },
    build: {
      rollupOptions: {
        output: {
          // Keep the shared vendor code cacheable and separate from route chunks.
          manualChunks(id) {
            if (!id.includes("node_modules")) return undefined;
            if (/[\\/]node_modules[\\/](recharts|d3-|victory-vendor)/.test(id)) return "charts";
            if (/[\\/]node_modules[\\/](react|react-dom|scheduler|react-router)[\\/]/.test(id)) return "react";
            return undefined;
          },
        },
      },
    },
    test: {
      environment: "jsdom",
      setupFiles: ["./src/test/setup.js"],
      css: false,
      restoreMocks: true,
    },
  };
});
