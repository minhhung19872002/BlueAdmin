import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiError, http } from './client';
import type { Source } from './users';
import { jitter, mbps, median, type Metric } from '../lib/networkTest';

/** An office and its address ranges (docs/11 M-292). */
export interface NetworkLocationInput {
  id?: string | null;
  name: string;
  city: string | null;
  country: string | null;
  subnets: string[];
  egressRanges: string[];
}

export interface NetworkLocation extends NetworkLocationInput {
  id: string;
}

export interface NetworkLocations {
  locations: NetworkLocation[];
  canEdit: boolean;
  version: string;
}

export function useNetworkLocations() {
  const qc = useQueryClient();
  return {
    get: useQuery({ queryKey: ['network-locations'], queryFn: ({ signal }) => http.get<NetworkLocations>('/api/health/network/locations', signal) }),
    save: useMutation({
      mutationFn: (locations: NetworkLocationInput[]) => http.put<NetworkLocations>('/api/health/network/locations', { locations }, qc.getQueryData<NetworkLocations>(['network-locations'])?.version),
      onSuccess: (d) => qc.setQueryData(['network-locations'], d),
      // Another admin changed the list: the new one loads behind the drawer, and saving again adds to it.
      onError: () => void qc.invalidateQueries({ queryKey: ['network-locations'] }),
    }),
  };
}

export interface NetworkUse {
  network: string;
  sessions: number;
  poorSessions: number;
}

export interface OfficeQuality {
  id: string;
  name: string;
  sessions: number;
  poorSessions: number;
  days: { date: string; sessions: number; poorSessions: number }[];
}

/** Calls and meetings by the office they came from (docs/11 M-291 to M-293). */
export interface NetworkQuality {
  period: string;
  sessions: number;
  poorSessions: number;
  offices: OfficeQuality[];
  networks: NetworkUse[];
  unknown: NetworkUse;
  products: string[];
  sources: Source<boolean>[];
}

/** Read again when the offices change: they decide which sessions are whose. */
export const useNetworkQuality = (period: string, offices: NetworkLocation[] | undefined) =>
  useQuery({
    queryKey: ['network-quality', period, offices?.map((o) => o.id + o.egressRanges.join()).join('|')],
    queryFn: ({ signal }) => http.get<NetworkQuality>(`/api/health/network/quality?period=${period}`, signal),
    enabled: offices !== undefined,
  });

export interface NetworkTestPlace {
  address: string | null;
  office: string | null;
}

export interface NetworkTestResult extends NetworkTestPlace {
  metrics: Record<Metric, number>;
}

const PINGS = 10;
const BYTES = 1_000_000;

/** Times this browser's calls to BlueAdmin. The small file is asked fresh each time and needs no session check on the server. */
export async function runNetworkTest(onStep: (percent: number) => void): Promise<NetworkTestResult> {
  const place = await http.get<NetworkTestPlace>('/api/health/network/test');
  const times: number[] = [];
  let failed = 0;
  for (let i = 0; i < PINGS; i++) {
    const at = performance.now();
    try {
      const r = await fetch('/healthz', { cache: 'no-store' });
      await r.text();
      if (r.ok) times.push(performance.now() - at);
      else failed++;
    } catch {
      failed++;
    }
    onStep(Math.round(((i + 1) / PINGS) * 60));
  }
  // The first call may also open the connection.
  const steady = times.length > 1 ? times.slice(1) : times;

  let at = performance.now();
  const down = await fetch('/api/health/network/test/download', { cache: 'no-store', credentials: 'same-origin' });
  const size = (await down.arrayBuffer()).byteLength;
  if (!down.ok) throw new ApiError(down.status, `http_${down.status}`);
  const download = mbps(size, performance.now() - at);
  onStep(80);

  const file = new File([new Uint8Array(BYTES)], 'test.bin', { type: 'application/octet-stream' });
  at = performance.now();
  await http.upload<void>('/api/health/network/test/upload', file);
  const upload = mbps(BYTES, performance.now() - at);
  onStep(100);

  return { ...place, metrics: { response: median(steady), jitter: jitter(steady), failed: (failed / PINGS) * 100, download, upload } };
}
