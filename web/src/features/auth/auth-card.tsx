import type { ReactNode } from "react";
import { Link } from "react-router";
import { Backdrop } from "@/components/backdrop";
import { Logo } from "@/components/logo";
import { ThemeToggle } from "@/components/theme-toggle";
import {
  Card,
  CardContent,
  CardDescription,
  CardFooter,
  CardHeader,
} from "@/components/ui/card";

type Props = {
  title: string;
  description?: ReactNode;
  footer?: ReactNode;
  children?: ReactNode;
};

/** The frame of every page used while signed out. */
export function AuthCard({ title, description, footer, children }: Props) {
  return (
    <main className="relative isolate flex min-h-svh flex-col items-center justify-center gap-6 p-4">
      <Backdrop />
      <div className="absolute top-4 right-4">
        <ThemeToggle />
      </div>
      <Link to="/" className="rounded-lg">
        <Logo className="text-xl" />
      </Link>
      <Card className="w-full max-w-sm shadow-lg [--card-spacing:--spacing(6)]">
        <CardHeader>
          <h1 className="text-xl font-semibold tracking-tight">{title}</h1>
          {description && <CardDescription>{description}</CardDescription>}
        </CardHeader>
        {children && (
          <CardContent className="grid gap-4">{children}</CardContent>
        )}
        {footer && (
          <CardFooter className="flex-col items-start gap-1.5 text-sm">
            {footer}
          </CardFooter>
        )}
      </Card>
    </main>
  );
}
