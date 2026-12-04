import type { ReactNode } from "react";
import { Link } from "react-router";
import { Logo } from "@/components/logo";
import { ThemeToggle } from "@/components/theme-toggle";
import { Button } from "@/components/ui/button";

const policies = [
  { to: "/help", label: "User manual" },
  { to: "/privacy", label: "Privacy" },
  { to: "/terms", label: "Terms" },
  { to: "/refunds", label: "Refunds" },
];

/** The frame of the public pages: the landing page and the policies. */
export function MarketingLayout({ children }: { children: ReactNode }) {
  return (
    <div className="flex min-h-svh flex-col">
      <header className="sticky top-0 z-10 flex flex-wrap items-center justify-between gap-2 border-b bg-background/85 px-4 py-3 backdrop-blur-sm sm:px-8">
        <Link to="/" className="rounded-lg">
          <Logo />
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

      <main className="relative isolate flex-1 px-4 py-12 sm:px-8 sm:py-16">
        {children}
      </main>

      <footer className="flex flex-wrap items-center justify-between gap-4 border-t px-4 py-6 text-sm text-muted-foreground sm:px-8">
        <Logo className="text-foreground" />
        <nav aria-label="Footer" className="flex flex-wrap gap-5">
          {policies.map((policy) => (
            <Link
              key={policy.to}
              to={policy.to}
              className="transition-colors hover:text-foreground"
            >
              {policy.label}
            </Link>
          ))}
        </nav>
      </footer>
    </div>
  );
}
