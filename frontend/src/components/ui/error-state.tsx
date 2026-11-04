import { Button } from "./button";

export function ErrorState({ title, text, retry }: { title: string; text: string; retry: string }) {
  return (
    <div role="alert" className="rounded-2xl border border-red-200 bg-red-50 p-10 text-center">
      <p className="text-lg font-bold text-red-900">{title}</p>
      <p className="mx-auto mt-2 max-w-md text-sm text-red-800">{text}</p>
      <Button variant="ghost" className="mt-5">{retry}</Button>
    </div>
  );
}
