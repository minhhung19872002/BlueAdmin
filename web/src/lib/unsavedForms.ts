import { createContext, useCallback, useContext, useEffect, useRef } from 'react';
import { useDiscardGuard } from './useDiscardGuard';

/** What a form inside a panel calls while it has changes not saved; what it gets back is called once they are saved or gone. */
type Report = () => () => void;

const UnsavedForms = createContext<Report | null>(null);
export const UnsavedFormsProvider = UnsavedForms.Provider;

/** A panel that shows forms of other components (settings, an app): it asks before closing while any of them has unsaved changes. */
export function useUnsavedForms(onClose: () => void) {
  const guard = useDiscardGuard(onClose);
  const { changed, clean } = guard;
  const open = useRef(0);
  const report = useCallback<Report>(() => {
    open.current += 1;
    changed();
    return () => {
      open.current -= 1;
      if (open.current === 0) clean();
    };
  }, [changed, clean]);
  return { report, close: guard.close, done: guard.done };
}

/** A form tells the panel around it, if there is one, that it has changes not saved yet. */
export function useUnsaved(dirty: boolean) {
  const report = useContext(UnsavedForms);
  useEffect(() => (dirty && report ? report() : undefined), [dirty, report]);
}
