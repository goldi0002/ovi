/**
 * What someone typed as a web address, with the "https://" people leave off added: "example.com/menu" becomes
 * "https://example.com/menu". Anything that has a scheme, or doesn't look like an address, is returned as typed
 * (trimmed); whether a URL is allowed is the server's call (LinkRules).
 */
export function completeUrl(text: string): string {
  const typed = text.trim();
  // "example.com:8080/x" also starts like a scheme, but what follows its colon is a port.
  if (/^[a-z][a-z0-9+.-]*:(?!\d)/i.test(typed)) return typed;
  const address = typed.replace(/^\/\//, "");
  // A dotted host, then nothing or a port, path, query or fragment. No "@": that is an email address.
  return /^[^\s/?#@:]+\.[^\s/?#@:.]+\.?(:\d+)?([/?#]\S*)?$/.test(address) ? `https://${address}` : typed;
}

/** Whether the text could be sent as a web address at all: it has a scheme, or got one from completeUrl. */
export function looksLikeUrl(text: string): boolean {
  return /^[a-z][a-z0-9+.-]*:(?!\d)\S+$/i.test(completeUrl(text));
}
