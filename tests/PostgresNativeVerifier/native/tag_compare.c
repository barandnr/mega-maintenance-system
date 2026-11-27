#include "postgres.h"

#include <openssl/crypto.h>

#include "access/detoast.h"
#include "fmgr.h"
#include "varatt.h"

#define TAG_BYTES 32

PG_MODULE_MAGIC;
PG_FUNCTION_INFO_V1(c3a2b_equal_tag);

Datum
c3a2b_equal_tag(PG_FUNCTION_ARGS)
{
	bytea *left;
	bytea *right;
	bool equal = false;

	if (PG_NARGS() != 2 || PG_ARGISNULL(0) || PG_ARGISNULL(1))
		PG_RETURN_BOOL(false);

	/* Reject oversized values using length metadata before fetching TOAST data. */
	if (toast_raw_datum_size(PG_GETARG_DATUM(0)) != VARHDRSZ + TAG_BYTES ||
		toast_raw_datum_size(PG_GETARG_DATUM(1)) != VARHDRSZ + TAG_BYTES)
		PG_RETURN_BOOL(false);

	left = PG_GETARG_BYTEA_PP(0);
	right = PG_GETARG_BYTEA_PP(1);

	/* Check both actual lengths before reading their payloads. */
	if (VARSIZE_ANY_EXHDR(left) == TAG_BYTES &&
		VARSIZE_ANY_EXHDR(right) == TAG_BYTES)
		equal = CRYPTO_memcmp(VARDATA_ANY(left), VARDATA_ANY(right), TAG_BYTES) == 0;

	PG_FREE_IF_COPY(left, 0);
	PG_FREE_IF_COPY(right, 1);
	PG_RETURN_BOOL(equal);
}
