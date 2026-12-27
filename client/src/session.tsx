import { createContext, use, type ReactNode } from 'react';
import { useParams } from 'react-router';
import type { Me, OrgRole, Role } from './api/types';

export const MeContext = createContext<Me | null>(null);

export function useMe(): Me {
  const me = use(MeContext);
  if (!me) throw new Error('Not signed in');
  return me;
}

export type Permission = 'contribute' | 'audit' | 'manage';
const Roles: Role[] = ['viewer', 'contributor', 'auditor', 'orgAdmin'];
const Needed: Record<Permission, Role> = { contribute: 'contributor', audit: 'auditor', manage: 'orgAdmin' };

/** Hides what the role cannot do. The server decides: this only keeps useless buttons away. */
export function can(role: Role, permission: Permission): boolean {
  return Roles.indexOf(role) >= Roles.indexOf(Needed[permission]);
}

export interface Org extends OrgRole {
  /** The address of the organisation's data. */
  api: (path?: string) => string;
  /** The address of a page inside the organisation. */
  page: (path?: string) => string;
  can: (permission: Permission) => boolean;
}

const OrgContext = createContext<Org | null>(null);

export function OrgProvider({ children, missing }: { children: ReactNode; missing: ReactNode }) {
  const me = useMe();
  const { org: id } = useParams();
  const found = me.organizations.find((o) => o.id === id);
  if (!found) return missing;
  const org: Org = {
    ...found,
    api: (path = '') => `organizations/${found.id}${path && `/${path}`}`,
    page: (path = '') => `/o/${found.id}${path && `/${path}`}`,
    can: (permission) => can(found.role, permission),
  };
  return <OrgContext value={org}>{children}</OrgContext>;
}

export function useOrg(): Org {
  const org = use(OrgContext);
  if (!org) throw new Error('Outside an organisation');
  return org;
}
