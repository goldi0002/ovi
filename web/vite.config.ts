import { defineConfig } from "vitest/config";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";

// In development the API runs on :5080 (see docs/development.md); Vite proxies API calls to it.
const api = "http://localhost:5080";

export default defineConfig({
  plugins: [react(), tailwindcss()],
  server: {
    proxy: {
      "/api": api,
      "/health": api,
    },
  },
  build: {
    // Built files are served by the API from its wwwroot.
    outDir: "../src/Ovi.Api/wwwroot",
    emptyOutDir: true,
  },
  test: {
    environment: "jsdom",
    globals: true,
    setupFiles: ["./src/test/setup.ts"],
    // `npm run coverage` prints a summary and writes an HTML report to web/coverage (git-ignored).
    coverage: {
      provider: "v8",
      include: ["src/**/*.{ts,tsx}"],
      exclude: ["src/**/*.test.{ts,tsx}", "src/test/**"],
      reporter: ["text-summary", "html"],
    },
  },
});
