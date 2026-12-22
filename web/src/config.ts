/** Online accounts need a server on /api; the public site is static, so they stay hidden there. */
export const ACCOUNTS_ENABLED = import.meta.env.VITE_ACCOUNTS === 'on';
