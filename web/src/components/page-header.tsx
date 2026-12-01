import { ArrowLeftIcon } from "lucide-react";
import type { ReactNode } from "react";
import { Link } from "react-router";

type Props = {
  title: ReactNode;
  description?: ReactNode;
  /** The page this one belongs under. */
  back?: { to: string; label: string };
  /** The page's own actions, shown beside the title. */
  children?: ReactNode;
};

/** The top of every page in the app. */
export function PageHeader({ title, description, back, children }: Props) {
  return (
    <div className="flex flex-wrap items-end gap-x-4 gap-y-3">
      <div className="mr-auto grid min-w-0 gap-1">
        {back && (
          <Link
            to={back.to}
            className="mb-1 flex w-fit items-center gap-1.5 text-sm text-muted-foreground transition-colors hover:text-foreground"
          >
            <ArrowLeftIcon aria-hidden="true" className="size-3.5" />
            {back.label}
          </Link>
        )}
        <h1 className="text-2xl font-semibold tracking-tight break-words">
          {title}
        </h1>
        {description && (
          <p className="text-sm text-muted-foreground">{description}</p>
        )}
      </div>
      {children && (
        <div className="flex flex-wrap items-center gap-2">{children}</div>
      )}
    </div>
  );
}
