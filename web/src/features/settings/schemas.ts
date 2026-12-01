import { z } from "zod";
import { newPassword } from "@/features/auth/schemas";

// These mirror the API's rules, which remain the authority.
export const profileSchema = z.object({
  name: z
    .string()
    .trim()
    .min(1, "Enter a name.")
    .max(200, "Use 200 characters at the most."),
  /** Empty means not chosen. */
  timeZone: z.string(),
});

export const passwordSchema = z
  .object({
    currentPassword: z.string().min(1, "Enter your current password."),
    newPassword,
    confirmPassword: z.string(),
  })
  .refine((values) => values.newPassword === values.confirmPassword, {
    path: ["confirmPassword"],
    message: "The two new passwords don't match.",
  });

export const deleteAccountSchema = z.object({
  password: z.string().min(1, "Enter your password."),
});

export type ProfileValues = z.infer<typeof profileSchema>;
export type PasswordValues = z.infer<typeof passwordSchema>;
export type DeleteAccountValues = z.infer<typeof deleteAccountSchema>;
