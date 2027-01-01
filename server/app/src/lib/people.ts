/** A user name made from a name: "Åsa Lind" is "asalind". Only what the server takes in one. */
export const suggestName = (name: string) =>
  name.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase().replace(/[^a-z0-9._-]+/g, '').slice(0, 32);
