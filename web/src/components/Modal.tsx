import { useEffect, useRef } from 'react';
import type { ReactNode } from 'react';

/** Native modal dialog: focus moves in, stays in, and returns to the opener; Escape closes. */
export function Modal({
  label,
  className = '',
  onClose,
  children
}: {
  label: string;
  className?: string;
  onClose: () => void;
  children: ReactNode;
}) {
  const ref = useRef<HTMLDialogElement>(null);

  useEffect(() => {
    const dialog = ref.current;
    if (!dialog) return;
    const opener = document.activeElement;
    dialog.showModal();
    return () => {
      dialog.close();
      if (opener instanceof HTMLElement) opener.focus({ preventScroll: true });
    };
  }, []);

  return (
    <dialog
      ref={ref}
      className={`cad-account ${className}`}
      aria-label={label}
      aria-modal="true"
      onCancel={(e) => {
        e.preventDefault();
        onClose();
      }}
      onMouseDown={(e) => {
        // The backdrop belongs to the dialog element; its content sits in the inner box.
        if (e.target === e.currentTarget) onClose();
      }}
    >
      <div className="cad-account-box">{children}</div>
    </dialog>
  );
}
