import { useId, type ReactNode } from "react";
import { Label } from "@/components/ui/label";

type ControlProps = {
  id: string;
  "aria-invalid": boolean;
  "aria-describedby": string | undefined;
};

type Props = {
  label: string;
  error?: string;
  hint?: ReactNode;
  children: (control: ControlProps) => ReactNode;
};

/** A labelled control with its hint and error, linked for screen readers. */
export function FormField({ label, error, hint, children }: Props) {
  const id = useId();
  const noteId = `${id}-note`;

  // content-start keeps fields in a row aligned when only one has a hint.
  return (
    <div className="grid content-start gap-1.5">
      <Label htmlFor={id}>{label}</Label>
      {children({
        id,
        "aria-invalid": Boolean(error),
        "aria-describedby": error || hint ? noteId : undefined,
      })}
      {(error || hint) && (
        <p
          id={noteId}
          className={
            error ? "text-sm text-destructive" : "text-sm text-muted-foreground"
          }
        >
          {error ?? hint}
        </p>
      )}
    </div>
  );
}
