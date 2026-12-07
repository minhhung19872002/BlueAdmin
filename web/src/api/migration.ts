import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { http } from "./client";
import type { Source } from "./users";

/** Data migration into BlueMail from Microsoft 365 / Google Workspace (BlueMail P-MAIL-13). BlueMail keeps the secrets. */
export type MigrationKind = "M365" | "GOOGLE";
export const workloads = [
  "MAIL",
  "CALENDAR",
  "CONTACTS",
  "RULES",
  "SIGNATURES",
] as const;
export type Workload = (typeof workloads)[number];

export interface ConnectionCheck {
  signedIn: boolean;
  signInError: string | null;
  canReadUsers: boolean | null;
  canReadMail: boolean | null;
  canReadCalendar: boolean | null;
  canReadContacts: boolean | null;
  canReadRules: boolean | null;
  testedAddress: string | null;
  detail: string | null;
}

export interface MigrationConnection {
  id: string;
  kind: MigrationKind;
  name: string;
  directoryId: string | null;
  clientId: string | null;
  clientEmail: string | null;
  hasSecret: boolean;
  secretExpiresAt: string | null;
  createdAt: string;
  checkedAt: string | null;
  check: ConnectionCheck | null;
  etag: string;
}

export interface MigrationBatch {
  id: string;
  name: string;
  connectionId: string;
  kind: MigrationKind;
  workloads: Workload[];
  status: string;
  counts: {
    users: number;
    queued: number;
    running: number;
    done: number;
    failed: number;
    cancelled: number;
    notStarted: number;
  };
  runs: number;
  lastRunAt: string | null;
  mailSince?: string | null;
  createdAt: string;
}

export interface WorkloadReport {
  imported: number;
  updated: number;
  skipped: number;
  failed: number;
  error: string | null;
}

export interface MigrationPerson {
  sourceAddress: string;
  userId: string | null;
  targetEmail: string | null;
  jobId: string | null;
  status: string;
  total: number;
  imported: number;
  skipped: number;
  failed: number;
  error: string | null;
  current: string | null;
  startedAt: string | null;
  finishedAt: string | null;
  report: {
    workloads: Partial<Record<Workload, WorkloadReport>>;
    unmapped: { workload: string; item: string; reason: string }[];
    unmappedTotal: number;
  } | null;
}

export interface MigrationBatchDetail {
  batch: MigrationBatch;
  users: MigrationPerson[];
}

interface Page<T> {
  items: T[];
  nextCursor: string | null;
}

export interface MigrationOverview {
  connections: Source<Page<MigrationConnection>>;
  batches: Source<Page<MigrationBatch>>;
  nextCursor: string | null;
}

export type ConnectionValues = {
  kind?: MigrationKind;
  name?: string;
  directoryId?: string;
  clientId?: string;
  secret?: string;
  secretExpiresAt?: string | null;
  serviceAccountKey?: string;
};

export interface NewBatch {
  connectionId: string;
  name: string;
  workloads: Workload[];
  users: { source: string; target: string }[];
  start: boolean;
  /** Only mail received from this moment on (BlueMail d84bdf4); null = all mail. */
  mailSince: string | null;
}

const base = "/api/migration";
const id = (x: string) => encodeURIComponent(x);

export function useMigration() {
  const qc = useQueryClient();
  const refresh = () => void qc.invalidateQueries({ queryKey: ["migration"] });
  return {
    overview: useQuery({
      queryKey: ["migration"],
      queryFn: ({ signal }) => http.get<MigrationOverview>(base, signal),
    }),
    createConnection: useMutation({
      mutationFn: (v: ConnectionValues) =>
        http.post<MigrationConnection>(`${base}/connections`, v),
      onSuccess: refresh,
    }),
    updateConnection: useMutation({
      mutationFn: (v: {
        id: string;
        etag: string;
        changes: ConnectionValues;
      }) =>
        http.patch<MigrationConnection>(
          `${base}/connections/${id(v.id)}`,
          v.changes,
          v.etag,
        ),
      onSuccess: refresh,
    }),
    removeConnection: useMutation({
      mutationFn: (x: string) => http.del<void>(`${base}/connections/${id(x)}`),
      onSuccess: refresh,
    }),
    forgetSecret: useMutation({
      mutationFn: (x: string) =>
        http.del<MigrationConnection>(`${base}/connections/${id(x)}/secret`),
      onSuccess: refresh,
    }),
    check: useMutation({
      mutationFn: (v: { id: string; testAddress: string | null }) =>
        http.post<MigrationConnection>(
          `${base}/connections/${id(v.id)}/check`,
          {
            testAddress: v.testAddress,
          },
        ),
      onSuccess: refresh,
    }),
    createBatch: useMutation({
      mutationFn: (v: NewBatch) =>
        http.post<MigrationBatchDetail>(`${base}/batches`, v),
      onSuccess: refresh,
    }),
    run: useMutation({
      mutationFn: (x: string) =>
        http.post<{ started: number; busy: string[] }>(
          `${base}/batches/${id(x)}/run`,
          {},
        ),
      onSuccess: refresh,
    }),
    cancel: useMutation({
      mutationFn: (x: string) =>
        http.post<number>(`${base}/batches/${id(x)}/cancel`, {}),
      onSuccess: refresh,
    }),
    removeBatch: useMutation({
      mutationFn: (x: string) => http.del<void>(`${base}/batches/${id(x)}`),
      onSuccess: refresh,
    }),
  };
}

export function useMigrationBatch(batchId: string | null) {
  return useQuery({
    queryKey: ["migration", "batch", batchId],
    enabled: batchId !== null,
    queryFn: ({ signal }) =>
      http.get<MigrationBatchDetail>(`${base}/batches/${id(batchId!)}`, signal),
    // A running batch moves on its own: look again every few seconds while it runs.
    refetchInterval: (q) =>
      q.state.data?.batch.status === "RUNNING" ? 5000 : false,
  });
}

export const errorsCsvUrl = (batchId: string, jobId: string) =>
  `${base}/batches/${id(batchId)}/jobs/${id(jobId)}/errors.csv`;

/** People pasted or uploaded as CSV: "source,target" per line; a header line and blank lines are skipped. */
export function parsePeople(text: string): {
  users: { source: string; target: string }[];
  badLines: number[];
} {
  const users: { source: string; target: string }[] = [];
  const badLines: number[] = [];
  text.split(/\r?\n/).forEach((line, i) => {
    const cells = line
      .split(/[,;\t]/)
      .map((c) => c.trim().replace(/^"|"$/g, ""));
    if (cells.every((c) => c === "")) return;
    if (i === 0 && !cells[0].includes("@")) return;
    if (cells.length < 2 || !cells[0].includes("@") || !cells[1].includes("@"))
      badLines.push(i + 1);
    else users.push({ source: cells[0], target: cells[1] });
  });
  return { users, badLines };
}
