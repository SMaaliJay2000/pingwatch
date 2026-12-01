import { Link } from "react-router";
import { Backdrop } from "@/components/backdrop";
import { Logo } from "@/components/logo";
import { Button } from "@/components/ui/button";

export function NotFoundPage() {
  return (
    <main className="relative isolate flex min-h-svh flex-col items-center justify-center gap-4 p-4 text-center">
      <Backdrop />
      <Logo />
      <p
        aria-hidden="true"
        className="text-6xl font-semibold tracking-tight text-primary dark:text-indigo-300"
      >
        404
      </p>
      <h1 className="text-2xl font-semibold">Page not found</h1>
      <p className="max-w-sm text-muted-foreground">
        The address may be wrong, or the page may have moved.
      </p>
      <Button asChild>
        <Link to="/app">Go to the dashboard</Link>
      </Button>
    </main>
  );
}
