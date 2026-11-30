import { Link } from "react-router";
import { Button } from "@/components/ui/button";

export function ComingSoonPage({ title }: { title: string }) {
  return (
    <>
      <h1 className="text-2xl font-semibold">{title}</h1>
      <p className="text-muted-foreground">This page isn't built yet.</p>
    </>
  );
}

export function NotFoundPage() {
  return (
    <main className="flex min-h-svh flex-col items-center justify-center gap-4 p-4">
      <h1 className="text-2xl font-semibold">Page not found</h1>
      <Button asChild>
        <Link to="/app">Go to the dashboard</Link>
      </Button>
    </main>
  );
}