import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, expect, it } from "vitest";
import type { AuthenticatedBrowserStatus } from "../api";
import { AuthenticationHistory } from "./AuthenticatedBrowserStatus";

afterEach(cleanup);
const status = {
  result: "Fail", session_state: "AUTHENTICATED", identity: { authenticated: true },
  observed_at_utc: "2026-09-11T01:39:07Z", failure_stage: "固定文字 AI",
} as AuthenticatedBrowserStatus;

it("does not report an AI failure as a login failure", () => {
  render(<AuthenticationHistory status={status} stale={false} />);
  expect(screen.getByText("登录认证正常")).toBeInTheDocument();
  expect(screen.queryByText("登录认证未通过")).not.toBeInTheDocument();
  expect(screen.getByText(/2026\/09\/11/)).toBeInTheDocument();
});

it("keeps unavailable data unknown", () => {
  render(<AuthenticationHistory status={status} stale />);
  expect(screen.getByText("状态未知")).toBeInTheDocument();
});
