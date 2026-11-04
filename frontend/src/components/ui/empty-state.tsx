import { Button } from "./button";

export function EmptyState({
  title,
  text,
  action,
}: {
  title: string;
  text: string;
  action?: string;
}) {
  return (
    <div className="rounded-2xl border border-dashed border-[var(--line)] bg-white p-10 text-center">
      <p className="text-lg font-bold">{title}</p>
      <p className="mx-auto mt-2 max-w-md text-sm text-[var(--muted)]">{text}</p>
      {action ? <Button className="mt-5">{action}</Button> : null}
    </div>
  );
}
