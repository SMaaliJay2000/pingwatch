import { ApiError } from "@/lib/api-error";
import { authPost, currentAccessToken, refreshSession } from "@/lib/auth";
import { http } from "@/lib/http";

type Options = { method?: "GET" | "POST" | "PUT" | "DELETE"; body?: unknown };

const sessionExpired = () =>
  new ApiError(401, "Your session has ended. Log in again.");

/** A request as the signed-in user. Refreshes the access token when needed. */
export async function api<T>(
  path: string,
  { method = "GET", body }: Options = {},
): Promise<T> {
  if (!currentAccessToken() && !(await refreshSession()))
    throw sessionExpired();

  const send = async () => {
    const response = await http.request<T>({
      url: path,
      method,
      data: body,
      headers: { Authorization: `Bearer ${currentAccessToken()}` },
    });
    return response.data;
  };

  try {
    return await send();
  } catch (error) {
    if (!(error instanceof ApiError && error.status === 401)) throw error;
    // Rejected before doing anything, so it is safe to send again.
    if (!(await refreshSession())) throw sessionExpired();
    return send();
  }
}

/** A request that needs no account: sign-up and the links sent by email. */
export const publicAuthPost = (path: string, body: unknown) =>
  authPost(path, body);

/** A read that needs no account, such as a public status page. */
export async function publicGet<T>(path: string): Promise<T> {
  return (await http.get<T>(path)).data;
}

export async function publicPost(path: string, body: unknown): Promise<void> {
  await http.post(path, body);
}
