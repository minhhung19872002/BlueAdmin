import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from './client';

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
}

export function useNetworkLocations() {
  const qc = useQueryClient();
  return {
    get: useQuery({ queryKey: ['network-locations'], queryFn: ({ signal }) => http.get<NetworkLocations>('/api/health/network/locations', signal) }),
    save: useMutation({
      mutationFn: (locations: NetworkLocationInput[]) => http.put<NetworkLocations>('/api/health/network/locations', { locations }),
      onSuccess: (d) => qc.setQueryData(['network-locations'], d),
    }),
  };
}
