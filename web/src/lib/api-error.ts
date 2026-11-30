import { isAxiosError } from "axios";

/** An RFC 7807 problem from the API, or a failure to reach it (status 0). */
export class ApiError extends Error {
  readonly status: number;
  /** "plan_limit" when the account's plan doesn't allow the request. */
  readonly code: string | undefined;
  /** The first message for each field, keyed as in the request body. */
  readonly fieldErrors: Record<string, string>;

  constructor(
    status: number,
    message: string,
    code?: string,
    fieldErrors: Record<string, string> = {},
  ) {
    super(message);
    this.name = "ApiError";
    this.status = status;
    this.code = code;
    this.fieldErrors = fieldErrors;
  }

  /** From a failed axios request. */
  static from(error: unknown) {
    const response = isAxiosError(error) ? error.response : undefined;
    if (!response) {
      return new ApiError(
        0,
        "Can't reach the server. Check your connection and try again.",
      );
    }

    if (response.status === 429) {
      return new ApiError(
        429,
        "Too many attempts. Wait a minute and try again.",
      );
    }

    // A body that isn't a problem document has none of these.
    const problem = (response.data ?? {}) as {
      title?: string;
      detail?: string;
      code?: string;
      errors?: Record<string, string[]>;
    };
    const fieldErrors = Object.fromEntries(
      Object.entries(problem.errors ?? {}).map(([field, messages]) => [
        field,
        messages[0] ?? "Invalid value.",
      ]),
    );

    const message =
      Object.values(fieldErrors)[0] ??
      problem.detail ??
      problem.title ??
      "Something went wrong. Try again.";

    return new ApiError(response.status, message, problem.code, fieldErrors);
  }
}
