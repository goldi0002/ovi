import { defineConfig } from "vitest/config";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";

// In development the API runs on :5080 (see docs/development.md); Vite proxies API calls to it.
const api = "http://localhost:5080";

export default defineConfig({
  plugins: [react(), tailwindcss()],
  // "@/api" means src/api.ts. Tests (in web/tests) use it to import the code they test; keep it in step with tsconfig.json.
  resolve: {
    alias: { "@": "/src" }, // Vite reads a leading "/" as the project root
  },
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
    include: ["tests/**/*.test.{ts,tsx}"],
    setupFiles: ["./tests/support/setup.ts"],
    // `npm run coverage` prints a summary and writes an HTML report to web/coverage (git-ignored).
    coverage: {
      provider: "v8",
      include: ["src/**/*.{ts,tsx}"],
      reporter: ["text-summary", "html"],
    },
  },
});
