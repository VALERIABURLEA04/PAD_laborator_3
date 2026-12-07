import { mkdir, readFile, readdir, writeFile } from "node:fs/promises";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const root = dirname(fileURLToPath(import.meta.url));
const source = join(root, "task-definitions");
const destination = join(root, "rendered");

const replacements = {
  ACCOUNT_ID: process.env.AWS_ACCOUNT_ID,
  REGION: process.env.AWS_REGION,
  IMAGE_TAG: process.env.IMAGE_TAG,
  EXECUTION_ROLE_ARN: process.env.ECS_EXECUTION_ROLE_ARN,
  ATLAS_URI_1_SECRET_ARN: process.env.ATLAS_URI_1_SECRET_ARN,
  ATLAS_URI_2_SECRET_ARN: process.env.ATLAS_URI_2_SECRET_ARN,
  ATLAS_URI_3_SECRET_ARN: process.env.ATLAS_URI_3_SECRET_ARN,
  GATEWAY_ADMIN_TOKEN_SECRET_ARN: process.env.GATEWAY_ADMIN_TOKEN_SECRET_ARN
};

const missing = Object.entries(replacements).filter(([, value]) => !value).map(([key]) => key);
if (missing.length) {
  throw new Error(`Set these environment variables first: ${missing.join(", ")}`);
}
if (!/^\d{12}$/.test(replacements.ACCOUNT_ID)) throw new Error("AWS_ACCOUNT_ID must contain 12 digits.");
if (!/^[a-z0-9-]+$/.test(replacements.REGION)) throw new Error("AWS_REGION is invalid.");

await mkdir(destination, { recursive: true });
for (const name of (await readdir(source)).filter(name => name.endsWith(".task.json")).sort()) {
  let content = await readFile(join(source, name), "utf8");
  for (const [placeholder, value] of Object.entries(replacements)) {
    content = content.replaceAll(placeholder, value);
  }
  const task = JSON.parse(content);
  if (!task.family || !task.containerDefinitions?.length) {
    throw new Error(`${name} is not an ECS task definition.`);
  }
  await writeFile(join(destination, name), JSON.stringify(task, null, 2) + "\n");
  process.stdout.write(`${name} ready\n`);
}
