import { Checkbox } from 'antd';
import type { TableRowSelection } from 'antd/es/table/interface';
import { useTranslation } from 'react-i18next';

/**
 * Row selection whose checkboxes have accessible names (WCAG 4.1.2): Ant Design leaves the row and "select all" inputs unlabeled.
 */
export function useLabelledSelection<T>(
  rows: readonly T[],
  keyOf: (row: T) => string,
  nameOf: (row: T) => string,
  selected: string[],
  setSelected: (keys: string[]) => void,
): TableRowSelection<T> {
  const { t } = useTranslation();
  const keys = rows.map(keyOf);
  const chosen = keys.filter((k) => selected.includes(k)).length;
  return {
    selectedRowKeys: selected,
    onChange: (k) => setSelected(k as string[]),
    columnTitle: (
      <Checkbox
        aria-label={t('common.selectAll')}
        checked={keys.length > 0 && chosen === keys.length}
        indeterminate={chosen > 0 && chosen < keys.length}
        disabled={keys.length === 0}
        onChange={(e) => setSelected(e.target.checked ? keys : [])}
      />
    ),
    getCheckboxProps: (row: T) => ({ 'aria-label': t('common.selectRow', { name: nameOf(row) }) }) as Record<string, string>,
  };
}
