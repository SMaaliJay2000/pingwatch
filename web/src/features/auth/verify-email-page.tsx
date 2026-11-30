import { useQuery } from "@tanstack/react-query";
import { Link, useSearchParams } from "react-router";
import { publicAuthPost } from "@/lib/api";
import { ApiError } from "@/lib/api-error";
import { AuthCard } from "./auth-card";

export function VerifyEmailPage() {
  const [params] = useSearchParams();
  const userId = params.get("userId") ?? "";
  const token = params.get("token") ?? "";
  // A query, not an effect, so the link is only ever sent once.
  const verify = useQuery({
    queryKey: ["verify-email", userId, token],
    queryFn: async () => {
      await publicAuthPost("verify-email", { userId, token });
      return true;
    },
    retry: false,
    staleTime: Infinity,
  });

  const logIn = (
    <Link className="underline" to="/login">
      Log in
    </Link>
  );

  if (verify.isPending) return <AuthCard title="Confirming your email…" />;

  if (verify.isSuccess) {
    return (
      <AuthCard
        title="Email confirmed"
        description="Your account is ready."
        footer={logIn}
      />
    );
  }

  const rejected =
    verify.error instanceof ApiError && verify.error.status === 400;

  return (
    <AuthCard
      title="We couldn't confirm your email"
      description={
        rejected
          ? "This link is invalid or has expired. Log in to get a new one."
          : verify.error.message
      }
      footer={logIn}
    />
  );
}
