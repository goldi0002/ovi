import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { focusRing } from "../../ui";

export interface MenuItem {
  label: string;
  icon?: ReactNode;
  /** What the item does; leave it out for a link. */
  onSelect?: () => void;
  /** Makes the item a link that opens in a new tab. */
  href?: string;
  /** The accessible name, when it says more than the label. */
  ariaLabel?: string;
  destructive?: boolean;
}

interface Props {
  /** The trigger's content and accessible name. */
  trigger: ReactNode;
  label: string;
  triggerClassName: string;
  items: MenuItem[];
  /** Something shown above the items, such as who is signed in. */
  header?: ReactNode;
  /** Which way the menu opens from the trigger. */
  placement?: "up" | "down";
  align?: "start" | "end";
  /** A tooltip for an icon-only trigger. */
  tip?: string;
}

/** A menu button: opens a small popover of actions, moved through with the arrow keys. */
export function Menu({ trigger, label, triggerClassName, items, header, placement = "down", align = "start", tip }: Props) {
  const [open, setOpen] = useState(false);
  const menuId = useId();
  const root = useRef<HTMLDivElement>(null);
  const triggerRef = useRef<HTMLButtonElement>(null);
  const itemRefs = useRef<(HTMLElement | null)[]>([]);

  useEffect(() => {
    if (!open) return;
    itemRefs.current[0]?.focus();
    const onDown = (e: MouseEvent) => {
      if (!root.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener("mousedown", onDown);
    return () => document.removeEventListener("mousedown", onDown);
  }, [open]);

  function close(refocus = true) {
    setOpen(false);
    if (refocus) triggerRef.current?.focus();
  }

  function onMenuKey(e: KeyboardEvent) {
    const list = itemRefs.current.filter(Boolean) as HTMLElement[];
    const at = list.indexOf(document.activeElement as HTMLElement);
    const move = (to: number) => {
      e.preventDefault();
      list[(to + list.length) % list.length]?.focus();
    };
    if (e.key === "ArrowDown") move(at + 1);
    else if (e.key === "ArrowUp") move(at - 1);
    else if (e.key === "Home") move(0);
    else if (e.key === "End") move(list.length - 1);
    else if (e.key === "Escape") {
      e.preventDefault();
      e.stopPropagation();
      close();
    } else if (e.key === "Tab") setOpen(false);
  }

  return (
    <div ref={root} className="relative min-w-0">
      <button
        ref={triggerRef}
        type="button"
        className={triggerClassName}
        aria-haspopup="menu"
        aria-expanded={open}
        aria-controls={open ? menuId : undefined}
        aria-label={label}
        data-tip={open ? undefined : tip}
        onClick={() => setOpen((v) => !v)}
        onKeyDown={(e) => {
          if (e.key === "ArrowDown" || e.key === "ArrowUp") {
            e.preventDefault();
            setOpen(true);
          }
        }}
      >
        {trigger}
      </button>
      {open && (
        <div
          id={menuId}
          role="menu"
          aria-label={label}
          onKeyDown={onMenuKey}
          className={`absolute z-30 w-60 animate-pop-in rounded-xl bg-raised p-1.5 shadow-sheet ${
            placement === "up" ? "bottom-full mb-2" : "top-full mt-2"
          } ${align === "end" ? "right-0" : "left-0"}`}
        >
          {header && <div className="border-b border-line px-2.5 pt-1.5 pb-2.5 mb-1.5">{header}</div>}
          {items.map((item, i) => {
            const shared = {
              ref: (el: HTMLElement | null) => {
                itemRefs.current[i] = el;
              },
              role: "menuitem",
              "aria-label": item.ariaLabel,
              className: `flex w-full cursor-pointer items-center gap-2.5 rounded-lg px-3 py-2 text-left pointer-coarse:py-2.5 text-[0.8125rem] font-medium hover:bg-hover focus:bg-hover [&_svg]:size-4 [&_svg]:text-muted ${focusRing} ${
                item.destructive ? "text-danger [&_svg]:text-danger" : "text-ink"
              }`,
              // Focus goes back to the trigger first, so a dialog the item opens returns it there.
              onClick: () => {
                close();
                item.onSelect?.();
              },
            };
            return item.href ? (
              <a key={item.label} {...shared} href={item.href} target="_blank" rel="noreferrer">
                {item.icon}
                {item.label}
              </a>
            ) : (
              <button key={item.label} {...shared} type="button">
                {item.icon}
                {item.label}
              </button>
            );
          })}
        </div>
      )}
    </div>
  );
}
