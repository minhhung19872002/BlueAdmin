import type { FormInstance } from 'antd';
import type { TFunction } from 'i18next';
import { ApiError } from '../api/client';
import { errorText } from '../components/Gated';

/**
 * Shows what the server refused under the field it names. `names` gives the form's field where it has another name than the
 * server's; "users[3].target" is the field "users". False when the form has no such field: the message is then shown elsewhere.
 */
export function showRefused(form: Pick<FormInstance, 'getFieldsError' | 'setFields' | 'scrollToField'>, t: TFunction, e: unknown, names: Record<string, string> = {}): boolean {
  if (!(e instanceof ApiError) || !e.field) return false;
  const field = e.field.replace(/\[.*$/, '');
  const wanted = names[field] ?? field;
  const item = form.getFieldsError().find((f) => f.name.join('.') === wanted);
  if (!item) return false;
  form.setFields([{ name: item.name, errors: [errorText(t, e)] }]);
  form.scrollToField(item.name, { block: 'center' });
  return true;
}
