import type { QueryClient } from '@tanstack/react-query';

/** Answers hold texts in the language they were asked in (posts, incidents, product labels): what is on screen is asked again, the rest dropped. */
export function forgetOtherLanguage(client: QueryClient): void {
  const answers = (q: { queryKey: readonly unknown[] }) => q.queryKey[0] !== 'me';
  client.removeQueries({ type: 'inactive', predicate: answers });
  void client.invalidateQueries({ predicate: answers });
}
