import type { ReactNode } from "react";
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
    <main className="relative flex min-h-svh flex-col items-center justify-center gap-6 p-4">
      <div className="absolute top-4 right-4">
        <ThemeToggle />
      </div>
      <p className="text-xl font-semibold">PingWatch</p>
      <Card className="w-full max-w-sm">
        <CardHeader>
          <h1 className="text-lg font-semibold">{title}</h1>
          {description && <CardDescription>{description}</CardDescription>}
        </CardHeader>
        {children && (
          <CardContent className="grid gap-4">{children}</CardContent>
        )}
        {footer && (
          <CardFooter className="flex-col items-start gap-1 text-sm">
            {footer}
          </CardFooter>
        )}
      </Card>
    </main>
  );
}
