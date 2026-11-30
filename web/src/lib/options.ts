import { t } from './i18n';

/** Select options for fixed values: the value sent to the API stays as it is, the label is translated. */
export const choices = (...values: string[]) => values.map((value) => ({ value, label: t(value) }));

/** Select options from [value, English label] pairs. */
export const labelled = (pairs: ReadonlyArray<readonly [string, string]>) => pairs.map(([value, label]) => ({ value, label: t(label) }));
