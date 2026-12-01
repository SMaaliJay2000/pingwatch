import { PageHeader } from "@/components/page-header";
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
      <PageHeader
        title="Settings"
        description="Your profile, password and account."
      />
      <div className="grid items-start gap-6 xl:grid-cols-2">
        <ProfileForm account={account.data} />
        <PasswordForm email={account.data.email ?? ""} />
      </div>
      <DeleteAccount />
    </>
  );
}
