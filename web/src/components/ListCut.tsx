import { Alert } from 'antd';

/** Said above a list that has only its first entries, so nobody takes it for all of them. */
export function ListCut({ show, text }: { show?: boolean; text: string }) {
  return show ? <Alert type="info" showIcon className="ba-gap" title={text} /> : null;
}
