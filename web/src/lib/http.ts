import axios from "axios";
import { ApiError } from "@/lib/api-error";

export const API_URL: string =
  import.meta.env.VITE_API_URL ??
  (import.meta.env.DEV ? "http://localhost:5080/api/v1" : "/api/v1");

/** Every call to the API goes through this. A failed one rejects with an ApiError. */
export const http = axios.create({ baseURL: API_URL });

http.interceptors.response.use(undefined, (error: unknown) =>
  Promise.reject(ApiError.from(error)),
);
