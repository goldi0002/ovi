import { Ellipsis, MessageCircle, Share2 } from "lucide-react";
import { button } from "../ui";
import { Menu, type MenuItem } from "./ui/Menu";

/** Shares a short link. X and WhatsApp open their own share page; nothing is loaded from them until then. */
export function ShareMenu({ url }: { url: string }) {
  const link = encodeURIComponent(url);
  const items: MenuItem[] = [
    { label: "Post on X", icon: <XLogo />, href: `https://x.com/intent/post?url=${link}` },
    { label: "Send on WhatsApp", icon: <MessageCircle />, href: `https://wa.me/?text=${link}` },
  ];
  // The device's own share sheet, where the browser has one.
  if (typeof navigator.share === "function")
    items.push({
      label: "More apps…",
      icon: <Ellipsis />,
      // Closing the sheet rejects the promise; there is nothing to report then.
      onSelect: () => void navigator.share({ url }).catch(() => undefined),
    });

  return (
    <Menu
      label={`Share ${url}`}
      triggerClassName={button("default", "md", "w-full")}
      trigger={
        <>
          <Share2 />
          Share
        </>
      }
      items={items}
    />
  );
}

function XLogo() {
  return (
    <svg viewBox="0 0 24 24" fill="currentColor" aria-hidden="true">
      <path d="M18.24 2.25h3.31l-7.23 8.26 8.5 11.24h-6.65l-5.22-6.82-5.96 6.82H1.68l7.73-8.84L1.25 2.25h6.83l4.71 6.23Zm-1.16 17.52h1.83L7.08 4.13H5.12Z" />
    </svg>
  );
}
