import { useMutation, useQuery } from '@tanstack/react-query';
import { http } from './client';

/** "Give feedback" about BlueAdmin (docs/11 M-018). */
export interface AdminFeedbackInput {
  rating: number | null;
  text: string;
  page: string | null;
  contactAllowed: boolean;
}

export interface AdminFeedbackItem {
  id: string;
  createdAt: string;
  tenantId: string | null;
  rating: number | null;
  text: string;
  page: string | null;
  contactAllowed: boolean;
  contactName: string | null;
  contactEmail: string | null;
}

export interface AdminFeedbackList {
  items: AdminFeedbackItem[];
  total: number;
  averageRating: number | null;
}

export const useSubmitAdminFeedback = () => useMutation({ mutationFn: (b: AdminFeedbackInput) => http.post<void>('/api/feedback', b) });

export const useAdminFeedbackList = () =>
  useQuery({ queryKey: ['admin-feedback'], queryFn: ({ signal }) => http.get<AdminFeedbackList>('/api/operator/admin-feedback', signal) });
