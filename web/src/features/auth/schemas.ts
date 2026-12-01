import { z } from "zod";

// These mirror the API's rules, which remain the authority.
const email = z.string().trim().pipe(z.email("Enter a valid email address."));

export const newPassword = z
  .string()
  .min(10, "Use at least 10 characters.")
  .max(128, "Use 128 characters at the most.");

export const signupSchema = z.object({ email, password: newPassword });

export const loginSchema = z.object({
  email,
  password: z.string().min(1, "Enter your password."),
});

export const forgotPasswordSchema = z.object({ email });

export const resetPasswordSchema = z.object({ password: newPassword });
