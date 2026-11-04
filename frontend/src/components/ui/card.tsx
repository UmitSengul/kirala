export function Card({ children }: { children: React.ReactNode }) {
  return (
    <article className="overflow-hidden rounded-2xl border border-[var(--line)] bg-[var(--surface)]">
      {children}
    </article>
  );
}
