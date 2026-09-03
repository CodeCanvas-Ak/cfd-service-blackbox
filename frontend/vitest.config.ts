import { defineConfig } from "vitest/config";
import react from "@vitejs/plugin-react";

export default defineConfig({
  plugins: [react()],
  test: {
    environment: "jsdom",
    setupFiles: "./src/test/setup.ts",
    include: ["src/**/*.{test,spec}.{ts,tsx}"],
    // The full jsdom suite can spend several seconds scheduling user-event
    // interactions; keep the timeout explicit instead of relying on Vitest's
    // 5s default, which caused false negatives in the acceptance-page tests.
    testTimeout: 10_000,
  },
});
