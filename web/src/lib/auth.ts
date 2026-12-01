import { useSyncExternalStore } from "react";
import { ApiError } from "@/lib/api-error";
import { http } from "@/lib/http";

export type SessionStatus = "unknown" | "signed-in" | "signed-out";

type Token = { accessToken: string; expiresAt: string };

// The access token lives in memory only, so scripts can't read it from storage. After a
// reload it is fetched again with the HTTP-only refresh cookie.
let token: Token | null = null;
let status: SessionStatus = "unknown";
let refreshing: Promise<boolean> | null = null;
const listeners = new Set<() => void>();

// Another tab signed in or out, possibly as someone else: start this one afresh.
const otherTabs = new BroadcastChannel("pingwatch-session");
otherTabs.onmessage = () => window.location.reload();

function setSession(next: Token | null) {
  token = next;
  const nextStatus: SessionStatus = next ? "signed-in" : "signed-out";
  if (status !== nextStatus) {
    status = nextStatus;
    listeners.forEach((listener) => listener());
  }
}

export function subscribeToSession(listener: () => void) {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

export const sessionStatus = () => status;

export const useSessionStatus = () =>
  useSyncExternalStore(subscribeToSession, sessionStatus);

/** The token, if it is good for at least another 30 seconds. */
export function currentAccessToken() {
  return token && Date.parse(token.expiresAt) - Date.now() > 30_000
    ? token.accessToken
    : null;
}

/** The auth endpoints use the refresh cookie, so it has to travel with them. */
export async function authPost<T = void>(path: string, body?: unknown) {
  const config = { withCredentials: true };
  return (await http.post<T>(`/auth/${path}`, body, config)).data;
}

// Every change to the refresh cookie happens one at a time, across all tabs. The server
// treats a refresh token that is used twice as stolen, and ends the session.
const withCookieLock = <T>(action: () => Promise<T>) =>
  navigator.locks.request("pingwatch-session", action);

/** Gets a new access token. False means there is no session any more. */
export function refreshSession(): Promise<boolean> {
  refreshing ??= withCookieLock(async () => {
    try {
      setSession(await authPost<Token>("refresh"));
      return true;
    } catch (error) {
      // Only a 401 is a sign-out. A server fault is not.
      if (!(error instanceof ApiError && error.status === 401)) throw error;
      setSession(null);
      return false;
    }
  }).finally(() => {
    refreshing = null;
  });

  return refreshing;
}

export function signIn(email: string, password: string) {
  return withCookieLock(async () => {
    setSession(await authPost<Token>("login", { email, password }));
    otherTabs.postMessage("changed");
  });
}

// These two use the refresh cookie as well as the access token, so they run under the
// cookie lock. The token is renewed first: renewing takes the same lock.
async function accountPost<T>(
  path: string,
  body: unknown,
  then?: (data: T) => void,
) {
  if (!currentAccessToken() && !(await refreshSession())) {
    throw new ApiError(401, "Your session has ended. Log in again.");
  }

  await withCookieLock(async () => {
    const response = await http.post<T>(`/account/${path}`, body, {
      withCredentials: true,
      headers: { Authorization: `Bearer ${token?.accessToken}` },
    });
    then?.(response.data);
  });
}

/** The server ends every session, and answers with a new one for this browser. */
export const changePassword = (currentPassword: string, newPassword: string) =>
  accountPost<Token>("password", { currentPassword, newPassword }, (next) => {
    setSession(next);
    otherTabs.postMessage("changed");
  });

/** Call endSession once the app has left the signed-in pages. */
export const deleteAccount = (password: string) =>
  accountPost("delete", { password });

export function endSession() {
  setSession(null);
  otherTabs.postMessage("changed");
}

export function signOut() {
  return withCookieLock(async () => {
    await authPost("logout");
    setSession(null);
    otherTabs.postMessage("changed");
  });
}
