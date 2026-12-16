import { Card, Table, Typography } from "antd";
import { useTranslation } from "react-i18next";

/** The kinds of app an organization meets on this page, and the Blue products themselves. */
const KINDS = ["SAML", "OIDC", "EXTERNAL", "BLUE"] as const;
type Kind = (typeof KINDS)[number];
/** YES: this page controls it; NO: not for this kind; LICENSES: done by giving or removing a licence. */
type Cell = "YES" | "NO" | "LICENSES";

/** What each control does per kind of app, as this page and the BlueID contract (4.4, 4.5) allow. */
const CONTROLS: { key: string; cells: Record<Kind, Cell> }[] = [
  {
    key: "add",
    cells: { SAML: "YES", OIDC: "NO", EXTERNAL: "YES", BLUE: "NO" },
  },
  {
    key: "assign",
    cells: { SAML: "YES", OIDC: "YES", EXTERNAL: "NO", BLUE: "LICENSES" },
  },
  {
    key: "required",
    cells: { SAML: "YES", OIDC: "YES", EXTERNAL: "NO", BLUE: "NO" },
  },
  {
    key: "turnOff",
    cells: { SAML: "YES", OIDC: "NO", EXTERNAL: "NO", BLUE: "NO" },
  },
  {
    key: "block",
    cells: { SAML: "NO", OIDC: "NO", EXTERNAL: "YES", BLUE: "NO" },
  },
  {
    key: "consent",
    cells: { SAML: "NO", OIDC: "YES", EXTERNAL: "YES", BLUE: "NO" },
  },
  {
    key: "provisioning",
    cells: { SAML: "YES", OIDC: "YES", EXTERNAL: "NO", BLUE: "NO" },
  },
  {
    key: "certificates",
    cells: { SAML: "YES", OIDC: "NO", EXTERNAL: "NO", BLUE: "NO" },
  },
  {
    key: "listing",
    cells: { SAML: "NO", OIDC: "YES", EXTERNAL: "NO", BLUE: "NO" },
  },
];

/** Integrated apps › what you can control (docs/11 M-205): one row per control, one column per kind of app. */
export function AppControls() {
  const { t } = useTranslation();
  return (
    <Card title={<h2 className="ba-card-title">{t("apps.controls.title")}</h2>}>
      <Typography.Paragraph type="secondary">
        {t("apps.controls.help")}
      </Typography.Paragraph>
      <div
        className="ba-table-scroll"
        tabIndex={0}
        role="region"
        aria-label={t("apps.controls.title")}
      >
        <Table
          rowKey="key"
          size="small"
          pagination={false}
          dataSource={CONTROLS}
          columns={[
            {
              title: t("apps.controls.control"),
              key: "control",
              render: (_, r) => (
                <>
                  <Typography.Text strong>
                    {t(`apps.controls.row.${r.key}`)}
                  </Typography.Text>
                  <br />
                  <Typography.Text type="secondary">
                    {t(`apps.controls.where.${r.key}`)}
                  </Typography.Text>
                </>
              ),
            },
            ...KINDS.map((k) => ({
              title: t(`apps.controls.kind.${k}`),
              key: k,
              render: (_: unknown, r: (typeof CONTROLS)[number]) =>
                t(`apps.controls.cell.${r.cells[k]}`),
            })),
          ]}
        />
      </div>
    </Card>
  );
}
