import type { SiteOwner } from "../api/sites";

export const siteOwnerName = (o: SiteOwner) =>
  o.displayName ?? o.userPrincipalName ?? o.id;
