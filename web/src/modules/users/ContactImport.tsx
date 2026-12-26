import { useState } from "react";
import {
  Alert,
  App,
  Button,
  Drawer,
  Space,
  Table,
  Tag,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import { ApiError } from "../../api/client";
import { readCommaCsv } from "../../lib/csvInput";
import type { ContactImportResult } from "../../api/contacts";
import { ExportButton } from "../../components/ExportButton";
import { errorText } from "../../components/Gated";

/** "Add multiple contacts" (A-019): a CSV of up to 200 contacts, each created at BlueMail, with the result of every row. */
export function ContactImport({
  open,
  onClose,
  run,
}: {
  open: boolean;
  onClose: () => void;
  run: (csv: string) => Promise<ContactImportResult>;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const fieldName = (f: string) =>
    f === "displayName" ? t("users.col.displayName") : t(f === "hiddenFromDirectory" ? "contacts.hideLabel" : `contacts.${f}`, { defaultValue: f });
  const [file, setFile] = useState<File | null>(null);
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<ContactImportResult | null>(null);
  const close = () => {
    setFile(null);
    setResult(null);
    onClose();
  };
  const submit = async () => {
    if (!file) return;
    setBusy(true);
    try {
      // A file saved again after it was chosen can no longer be read.
      const csv = await readCommaCsv(file).catch(() => {
        throw new ApiError(0, "file_unreadable");
      });
      setResult(await run(csv));
    } catch (e) {
      void message.error(errorText(t, e));
    } finally {
      setBusy(false);
    }
  };
  return (
    <Drawer
      open={open}
      size={560}
      title={t("contacts.import.title")}
      onClose={close}
      destroyOnHidden
    >
      <Space orientation="vertical" className="ba-full">
        <Typography.Paragraph>{t("contacts.import.help")}</Typography.Paragraph>
        <ExportButton href="/api/contacts/import/template">
          {t("contacts.import.template")}
        </ExportButton>
        <label className="ba-vertical">
          <Typography.Text strong>{t("contacts.import.file")}</Typography.Text>
          <input
            type="file"
            accept=".csv,text/csv"
            onChange={(e) => {
              setFile(e.target.files?.[0] ?? null);
              setResult(null);
            }}
          />
        </label>
        <Button
          type="primary"
          disabled={!file}
          loading={busy}
          onClick={() => void submit()}
        >
          {t("contacts.import.run")}
        </Button>
        {result && (
          <>
            <Alert
              type={result.failed === 0 ? "success" : "warning"}
              showIcon
              title={t("contacts.import.summary", {
                added: result.added,
                failed: result.failed,
              })}
            />
            <div
              className="ba-table-scroll"
              tabIndex={0}
              role="region"
              aria-label={t("contacts.import.results")}
            >
              <Table
                rowKey="row"
                size="small"
                pagination={false}
                dataSource={result.rows}
                columns={[
                  { title: t("contacts.import.col.row"), dataIndex: "row" },
                  {
                    title: t("contacts.import.col.email"),
                    dataIndex: "email",
                  },
                  {
                    title: t("contacts.import.col.result"),
                    key: "result",
                    render: (_, r) =>
                      r.ok ? (
                        <Tag color="success">{t("contacts.import.added")}</Tag>
                      ) : (
                        <Typography.Text type="danger">
                          {t(`error.${r.code}`, {
                            defaultValue: r.code ?? "",
                          })}
                          {r.field ? ` (${fieldName(r.field)})` : ""}
                        </Typography.Text>
                      ),
                  },
                ]}
              />
            </div>
          </>
        )}
      </Space>
    </Drawer>
  );
}
