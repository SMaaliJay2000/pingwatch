/** A faint grid and glow behind the top of a page. Decoration only. */
export function Backdrop() {
  return (
    <div
      aria-hidden="true"
      className="pointer-events-none absolute inset-x-0 top-0 -z-10 h-[34rem] overflow-hidden"
    >
      <div className="absolute inset-0 bg-[linear-gradient(to_right,var(--border)_1px,transparent_1px),linear-gradient(to_bottom,var(--border)_1px,transparent_1px)] mask-[radial-gradient(ellipse_at_top,black_20%,transparent_70%)] bg-size-[3rem_3rem]" />
      <div className="absolute -top-40 left-1/2 h-96 w-[48rem] max-w-none -translate-x-1/2 rounded-full bg-primary/15 blur-3xl dark:bg-primary/20" />
    </div>
  );
}
