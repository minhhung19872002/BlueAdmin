import { useEffect, useState } from 'react';
import { useSearchParams } from 'react-router-dom';

/** ?add=1 opens the page's "add" form (home quick actions, A-008), then leaves the address: a reload or Back must not open it again. */
export function useAddLink() {
  const [params, setParams] = useSearchParams();
  const asked = params.get('add') === '1';
  const [adding, setAdding] = useState(asked);
  useEffect(() => {
    if (!asked) return;
    setAdding(true);
    setParams(
      (p) => {
        const rest = new URLSearchParams(p);
        rest.delete('add');
        return rest;
      },
      { replace: true },
    );
  }, [asked, setParams]);
  return [adding, setAdding] as const;
}
