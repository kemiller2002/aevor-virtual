// Which failed requests the browser specs still report (WI-0243). Only a request the
// host answered below 400 with a whole body, which Chromium then calls ERR_ABORTED,
// is ignored; see `classifyFailure` in support.js for the trace evidence.
import { expect, test } from "@playwright/test";
import { classifyFailure } from "./support.js";

test("a completed answer reported as aborted is ignored", () => {
  expect(classifyFailure("net::ERR_ABORTED", { status: 200, bytes: 1191 })).toBe("ignore");
});

test("a real abort with no answer is reported", () => {
  expect(classifyFailure("net::ERR_ABORTED", undefined)).toBe("report");
});

test("an abort with an empty or errored answer is reported", () => {
  expect(classifyFailure("net::ERR_ABORTED", { status: 200, bytes: 0 })).toBe("report");
  expect(classifyFailure("net::ERR_ABORTED", { status: 500, bytes: 40 })).toBe("report");
  expect(classifyFailure("net::ERR_ABORTED", { status: 403, bytes: 40 })).toBe("report");
});

test("a network failure is reported even when the host answered", () => {
  expect(classifyFailure("net::ERR_CONNECTION_RESET", { status: 200, bytes: 1191 })).toBe("report");
  expect(classifyFailure("net::ERR_CONNECTION_REFUSED", undefined)).toBe("report");
  expect(classifyFailure(undefined, { status: 200, bytes: 10 })).toBe("report");
});
