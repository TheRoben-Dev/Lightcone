// Pages that are reached from more than one menu, and what the menu on your own name holds.
export interface Place { id: string; path: string; label: string; icon: string }
export const watchlist: Place = { id: 'watchlist', path: '/watchlist', label: 'Watchlist', icon: 'bookmark' };
/** Requests and polls: everything people vote on. Its name is only written here (and in sv.ts). */
export const ballot: Place = { id: 'ballot', path: '/ballot', label: 'Ballot Box', icon: 'ballot' };
export const addMedia: Place = { id: 'add', path: '/add', label: 'Add media', icon: 'upload' };

/** Under your name, below My page. Take the Watchlist out of this list and it's back in the side menu. */
export const MENU: Place[] = [watchlist, ballot, addMedia];
