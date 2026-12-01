import { ProblemAlert } from "@/components/problem-alert";
import { Skeleton } from "@/components/ui/skeleton";
import { useAccount } from "@/lib/account";
import { DeleteAccount } from "./delete-account";
import { PasswordForm } from "./password-form";
import { ProfileForm } from "./profile-form";

export function SettingsPage() {
  const account = useAccount();

  if (!account.data) {
    return account.error ? (
      <ProblemAlert
        error={account.error}
        onRetry={() => void account.refetch()}
      />
    ) : (
      <Skeleton className="h-96 w-full" aria-label="Loading settings" />
    );
  }

  return (
    <>
      <h1 className="text-2xl font-semibold">Settings</h1>
      <ProfileForm account={account.data} />
      <PasswordForm email={account.data.email ?? ""} />
      <DeleteAccount />
    </>
  );
}
