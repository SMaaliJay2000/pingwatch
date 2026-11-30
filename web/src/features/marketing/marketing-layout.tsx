import type { ReactNode } from "react";
import { Link } from "react-router";
import { ThemeToggle } from "@/components/theme-toggle";
import { Button } from "@/components/ui/button";

const policies = [
  { to: "/privacy", label: "Privacy" },
  { to: "/terms", label: "Terms" },
  { to: "/refunds", label: "Refunds" },
];

/** The frame of the public pages: the landing page and the policies. */
export function MarketingLayout({ children }: { children: ReactNode }) {
  return (
    <div className="flex min-h-svh flex-col">
      <header className="flex flex-wrap items-center justify-between gap-2 border-b px-4 py-3 sm:px-8">
        <Link to="/" className="text-lg font-semibold">
          PingWatch
        </Link>
        <nav aria-label="Account" className="flex items-center gap-2">
          <ThemeToggle />
          <Button asChild variant="ghost">
            <Link to="/login">Log in</Link>
          </Button>
          <Button asChild>
            <Link to="/signup">Sign up</Link>
          </Button>
        </nav>
      </header>

      <main className="flex-1 px-4 py-10 sm:px-8">{children}</main>

      <footer className="border-t px-4 py-4 text-sm text-muted-foreground sm:px-8">
        <nav aria-label="Policies" className="flex flex-wrap gap-4">
          {policies.map((policy) => (
            <Link
              key={policy.to}
              to={policy.to}
              className="hover:text-foreground hover:underline"
            >
              {policy.label}
            </Link>
          ))}
        </nav>
      </footer>
    </div>
  );
}
