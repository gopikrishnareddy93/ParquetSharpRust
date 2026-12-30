#ifndef PARQUET_SHARP_RUST_FFI_H
#define PARQUET_SHARP_RUST_FFI_H

#include <stdarg.h>
#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>
#include <stdlib.h>
/* A cancellation_flag may be NULL or point to one atomic byte, initially zero.
 * Set it to a nonzero value atomically to request cancellation, and keep it alive
 * until the synchronous call returns. Status 5 reports observed cancellation. */


typedef struct PsrType {
  uint32_t physical;
  uint32_t logical;
  int32_t length;
  int32_t precision;
  int32_t scale;
  int32_t bit_width;
  uint8_t signed_;
  uint32_t unit;
  uint8_t adjusted;
} PsrType;

typedef struct PsrColumn {
  const uint8_t *name;
  size_t name_length;
  uint8_t nullable;
  int32_t field_id;
  struct PsrType data_type;
  /**
   * Optional recursive schema JSON, supplied only on the first column.
   */
  const uint8_t *schema_json;
  size_t schema_json_length;
} PsrColumn;

typedef struct PsrOptions {
  uint32_t compression;
  int32_t compression_level;
  /**
   * 0 disables dictionaries, 1 enables them, 2 enables them only for byte-array columns.
   */
  uint8_t dictionary;
  uint8_t statistics;
  uint8_t page_checksum;
  uint8_t bloom_filter_enabled;
  uint8_t size_statistics_level;
  uint64_t page_size;
  uint64_t dictionary_size;
  uint64_t batch_size;
  uint64_t row_group_length;
  uint64_t max_statistics_size;
  uint32_t writer_version;
  double bloom_filter_fpp;
  uint64_t bloom_filter_ndv;
} PsrOptions;

typedef int32_t (*WriteCallback)(void *context, const uint8_t *data, size_t length);

typedef struct PsrColumnOptions {
  const uint8_t *path;
  size_t path_length;
  /**
   * u32::MAX inherits the global codec.
   */
  uint32_t compression;
  /**
   * i32::MIN inherits the global level.
   */
  int32_t compression_level;
  /**
   * 0 inherits, 1 disables, 2 enables.
   */
  uint8_t dictionary;
  /**
   * 0 inherits, 1 disables, 2 enables.
   */
  uint8_t statistics;
  /**
   * 0 inherits, 1 disables, 2 enables.
   */
  uint8_t write_page_index;
  /**
   * 0 inherits, 1 disables, 2 enables.
   */
  uint8_t bloom_filter;
  /**
   * <= 0.0 inherits the global FPP.
   */
  double bloom_filter_fpp;
  /**
   * 0 inherits the global NDV.
   */
  uint64_t bloom_filter_ndv;
} PsrColumnOptions;

typedef struct PsrColumnEncoding {
  const uint8_t *path;
  size_t path_length;
  uint32_t encoding;
} PsrColumnEncoding;

typedef struct PsrSortingColumn {
  int32_t column_index;
  uint8_t descending;
  uint8_t nulls_first;
} PsrSortingColumn;

typedef struct PsrColumnKey {
  const uint8_t *path;
  size_t path_length;
  const uint8_t *key;
  size_t key_length;
  const uint8_t *metadata;
  size_t metadata_length;
} PsrColumnKey;

typedef struct PsrEncryptionOptions {
  const uint8_t *footer_key;
  size_t footer_key_length;
  const uint8_t *aad_prefix;
  size_t aad_prefix_length;
  uint8_t plaintext_footer;
  uint8_t store_aad_prefix;
  const uint8_t *footer_key_metadata;
  size_t footer_key_metadata_length;
  const struct PsrColumnKey *columns;
  size_t column_count;
} PsrEncryptionOptions;

/**
 * Invoked only during the synchronous reader call. Copy a 16/32-byte key into
 * the provided buffer and return zero, or return nonzero on failure.
 */
typedef int32_t (*KeyRetrievalCallback)(void *context,
                                        const uint8_t *metadata,
                                        size_t metadata_length,
                                        uint8_t *key,
                                        size_t key_capacity,
                                        size_t *key_length);

typedef struct PsrDecryptionOptions {
  const uint8_t *footer_key;
  size_t footer_key_length;
  const uint8_t *aad_prefix;
  size_t aad_prefix_length;
  const struct PsrColumnKey *columns;
  size_t column_count;
  KeyRetrievalCallback key_retriever;
  void *key_retriever_context;
  uint8_t check_footer_integrity;
} PsrDecryptionOptions;

/**
 * Invoked by native reader handle when backed by a managed seekable stream or RandomAccessFile.
 */
typedef int32_t (*ReadAtCallback)(void *context,
                                  uint64_t position,
                                  uint8_t *buffer,
                                  size_t length,
                                  size_t *bytes_read);

#ifdef __cplusplus
extern "C" {
#endif // __cplusplus

uint32_t psr_abi_version(void);

int64_t psr_memory_bytes_allocated(void);

int64_t psr_memory_max_bytes(void);

void psr_memory_reset_peak(void);

int32_t psr_writer_create(const struct PsrColumn *columns,
                          size_t count,
                          const struct PsrOptions *options,
                          const uint8_t *created_by,
                          size_t created_by_length,
                          void *context,
                          WriteCallback callback,
                          void **handle,
                          char **error);

int32_t psr_writer_create_with_column_options(const struct PsrColumn *columns,
                                              size_t count,
                                              const struct PsrOptions *options,
                                              const uint8_t *created_by,
                                              size_t created_by_length,
                                              const struct PsrColumnOptions *column_options,
                                              size_t column_options_count,
                                              void *context,
                                              WriteCallback callback,
                                              void **handle,
                                              char **error);

int32_t psr_writer_create_with_encoding_options(const struct PsrColumn *columns,
                                                size_t count,
                                                const struct PsrOptions *options,
                                                const uint8_t *created_by,
                                                size_t created_by_length,
                                                const struct PsrColumnOptions *column_options,
                                                size_t column_options_count,
                                                uint32_t default_encoding,
                                                const struct PsrColumnEncoding *column_encodings,
                                                size_t column_encoding_count,
                                                void *context,
                                                WriteCallback callback,
                                                void **handle,
                                                char **error);

int32_t psr_writer_create_with_advanced_options(const struct PsrColumn *columns,
                                                size_t count,
                                                const struct PsrOptions *options,
                                                const uint8_t *created_by,
                                                size_t created_by_length,
                                                const struct PsrColumnOptions *column_options,
                                                size_t column_options_count,
                                                uint32_t default_encoding,
                                                const struct PsrColumnEncoding *column_encodings,
                                                size_t column_encoding_count,
                                                uint8_t write_page_index,
                                                const struct PsrSortingColumn *sorting_columns,
                                                size_t sorting_column_count,
                                                void *context,
                                                WriteCallback callback,
                                                void **handle,
                                                char **error);

int32_t psr_writer_create_with_encryption_options(const struct PsrColumn *columns,
                                                  size_t count,
                                                  const struct PsrOptions *options,
                                                  const uint8_t *created_by,
                                                  size_t created_by_length,
                                                  const struct PsrColumnOptions *column_options,
                                                  size_t column_options_count,
                                                  uint32_t default_encoding,
                                                  const struct PsrColumnEncoding *column_encodings,
                                                  size_t column_encoding_count,
                                                  uint8_t write_page_index,
                                                  const struct PsrSortingColumn *sorting_columns,
                                                  size_t sorting_column_count,
                                                  const struct PsrEncryptionOptions *encryption_options,
                                                  void *context,
                                                  WriteCallback callback,
                                                  void **handle,
                                                  char **error);

int32_t psr_writer_write_arrow_column(void *handle,
                                      uint64_t generation,
                                      uint32_t first_column_index,
                                      void *c_array,
                                      void *c_schema,
                                      uint32_t *out_leaf_count,
                                      uint64_t *out_bytes_written,
                                      const uint8_t *cancellation_flag,
                                      char **error);

void psr_arrow_release(void *c_array, void *c_schema);

int32_t psr_reader_read_arrow_batch(void *reader,
                                    size_t row_group_index,
                                    size_t row_offset,
                                    size_t max_rows,
                                    const size_t *leaf_indices,
                                    size_t leaf_count,
                                    void *c_target_schema,
                                    void *out_array,
                                    void *out_schema,
                                    const uint8_t *cancellation_flag,
                                    char **error);

int32_t psr_writer_append_row_group(void *handle, uint64_t *generation, char **error);

int32_t psr_writer_next_column(void *handle, uint64_t generation, uint32_t *index, char **error);

int32_t psr_writer_open_column(void *handle, uint64_t generation, uint32_t index, char **error);

int32_t psr_writer_row_group_metrics(void *handle,
                                     uint64_t generation,
                                     uint8_t buffered,
                                     uint64_t *bytes_written,
                                     uint64_t *compressed_bytes,
                                     char **error);

int32_t psr_writer_live_metrics(void *handle,
                                uint64_t *in_progress_rows,
                                uint64_t *estimated_in_progress_bytes,
                                uint64_t *estimated_memory_bytes,
                                uint64_t *total_rows_written,
                                uint64_t *row_groups_flushed,
                                uint64_t *total_uncompressed_bytes,
                                uint64_t *total_compressed_bytes,
                                uint64_t *peak_estimated_memory_bytes,
                                char **error);

int32_t psr_writer_row_group_live_metrics(void *handle,
                                          uint64_t generation,
                                          uint64_t *in_progress_rows,
                                          uint64_t *estimated_in_progress_bytes,
                                          uint64_t *estimated_memory_bytes,
                                          char **error);

int32_t psr_writer_close_column(void *handle,
                                uint64_t generation,
                                uint32_t index,
                                uint64_t *bytes_written,
                                const uint8_t *cancellation_flag,
                                char **error);

int32_t psr_writer_close_row_group(void *handle,
                                   uint64_t generation,
                                   const uint8_t *cancellation_flag,
                                   char **error);

int32_t psr_writer_write_batch(void *handle,
                               uint64_t generation,
                               uint32_t index,
                               const uint8_t *bytes,
                               size_t byte_count,
                               size_t count,
                               const int16_t *levels,
                               size_t level_count,
                               const uint8_t *cancellation_flag,
                               char **error);

int32_t psr_writer_write_batch_levels(void *handle,
                                      uint64_t generation,
                                      uint32_t index,
                                      const uint8_t *bytes,
                                      size_t byte_count,
                                      size_t count,
                                      const int16_t *definitions,
                                      const int16_t *repetitions,
                                      size_t level_count,
                                      const uint8_t *cancellation_flag,
                                      char **error);

int32_t psr_writer_metadata(void *handle,
                            const uint8_t *key,
                            size_t key_length,
                            const uint8_t *value,
                            size_t value_length,
                            char **error);

int32_t psr_writer_close(void *handle, const uint8_t *cancellation_flag, char **error);

int32_t psr_writer_close_with_metadata(void *handle,
                                       uint8_t **result,
                                       size_t *result_length,
                                       const uint8_t *cancellation_flag,
                                       char **error);

void psr_writer_free(void *handle);

void psr_error_free(char *error);

int32_t psr_reader_create_from_path(const uint8_t *path,
                                    size_t path_length,
                                    const struct PsrDecryptionOptions *decryption,
                                    uint32_t thrift_container_size_limit,
                                    uint32_t thrift_string_size_limit,
                                    void **out_reader,
                                    uint8_t **out_metadata_ptr,
                                    size_t *out_metadata_len,
                                    const uint8_t *cancellation_flag,
                                    char **error);

int32_t psr_reader_create_from_bytes(const uint8_t *data,
                                     size_t data_length,
                                     const struct PsrDecryptionOptions *decryption,
                                     uint32_t thrift_container_size_limit,
                                     uint32_t thrift_string_size_limit,
                                     void **out_reader,
                                     uint8_t **out_metadata_ptr,
                                     size_t *out_metadata_len,
                                     const uint8_t *cancellation_flag,
                                     char **error);

int32_t psr_reader_create_from_callbacks(void *context,
                                         ReadAtCallback read_at,
                                         uint64_t file_length,
                                         const struct PsrDecryptionOptions *decryption,
                                         uint32_t thrift_container_size_limit,
                                         uint32_t thrift_string_size_limit,
                                         void **out_reader,
                                         uint8_t **out_metadata_ptr,
                                         size_t *out_metadata_len,
                                         const uint8_t *cancellation_flag,
                                         char **error);

void psr_reader_free(void *reader);

int32_t psr_reader_set_verify_checksums(void *reader, uint8_t verify_checksums, char **error);

uint32_t psr_reader_footer_size(const void *reader);

int32_t psr_reader_handle_column_json(void *reader,
                                      size_t row_group_index,
                                      size_t column_index,
                                      uint8_t **result,
                                      size_t *result_length,
                                      char **error);

int32_t psr_reader_handle_column_binary(void *reader,
                                        size_t row_group_index,
                                        size_t column_index,
                                        uint8_t **result,
                                        size_t *result_length,
                                        const uint8_t *cancellation_flag,
                                        char **error);

int32_t psr_reader_handle_variant(void *reader,
                                  size_t row_group_index,
                                  const uint8_t *column_path,
                                  size_t column_path_length,
                                  int32_t mode,
                                  uint8_t **result,
                                  size_t *result_length,
                                  char **error);

int32_t psr_reader_handle_bloom_filter(void *reader,
                                       size_t row_group_index,
                                       size_t column_index,
                                       uint8_t **result,
                                       size_t *result_length,
                                       char **error);

int32_t psr_reader_metadata_json(const uint8_t *data,
                                 size_t data_length,
                                 uint8_t **result,
                                 size_t *result_length,
                                 char **error);

int32_t psr_reader_metadata_json_with_decryption(const uint8_t *data,
                                                 size_t data_length,
                                                 const struct PsrDecryptionOptions *decryption_options,
                                                 uint8_t **result,
                                                 size_t *result_length,
                                                 char **error);

int32_t psr_reader_column_json(const uint8_t *data,
                               size_t data_length,
                               uint32_t row_group_index,
                               uint32_t column_index,
                               uint8_t **result,
                               size_t *result_length,
                               char **error);

int32_t psr_reader_column_json_with_decryption(const uint8_t *data,
                                               size_t data_length,
                                               uint32_t row_group_index,
                                               uint32_t column_index,
                                               const struct PsrDecryptionOptions *decryption_options,
                                               uint8_t **result,
                                               size_t *result_length,
                                               char **error);

int32_t psr_reader_column_json_with_options(const uint8_t *data,
                                            size_t data_length,
                                            uint32_t row_group_index,
                                            uint32_t column_index,
                                            const struct PsrDecryptionOptions *decryption_options,
                                            uint8_t verify_checksums,
                                            uint8_t **result,
                                            size_t *result_length,
                                            char **error);

int32_t psr_writer_write_variant(void *handle,
                                 uint64_t generation,
                                 const uint8_t *bytes,
                                 size_t byte_count,
                                 uint32_t *columns_written,
                                 char **error);

int32_t psr_reader_variant(const uint8_t *data,
                           size_t data_length,
                           uint32_t row_group_index,
                           uint32_t first_column_index,
                           uint8_t **result,
                           size_t *result_length,
                           char **error);

int32_t psr_reader_variant_with_decryption(const uint8_t *data,
                                           size_t data_length,
                                           uint32_t row_group_index,
                                           uint32_t first_column_index,
                                           const struct PsrDecryptionOptions *decryption_options,
                                           uint8_t **result,
                                           size_t *result_length,
                                           char **error);

int32_t psr_reader_variant_with_options(const uint8_t *data,
                                        size_t data_length,
                                        uint32_t row_group_index,
                                        uint32_t first_column_index,
                                        const struct PsrDecryptionOptions *decryption_options,
                                        uint8_t verify_checksums,
                                        uint8_t **result,
                                        size_t *result_length,
                                        char **error);

int32_t psr_variant_from_json(const uint8_t *json,
                              size_t json_length,
                              uint8_t **result,
                              size_t *result_length,
                              char **error);

int32_t psr_variant_to_json(const uint8_t *metadata,
                            size_t metadata_length,
                            const uint8_t *value,
                            size_t value_length,
                            uint8_t **result,
                            size_t *result_length,
                            char **error);

int32_t psr_variant_validate(const uint8_t *metadata,
                             size_t metadata_length,
                             const uint8_t *value,
                             size_t value_length,
                             char **error);

int32_t psr_reader_bloom_filter(const uint8_t *data,
                                size_t data_length,
                                uint32_t row_group_index,
                                uint32_t column_index,
                                uint8_t **result,
                                size_t *result_length,
                                char **error);

int32_t psr_reader_bloom_filter_with_decryption(const uint8_t *data,
                                                size_t data_length,
                                                uint32_t row_group_index,
                                                uint32_t column_index,
                                                const struct PsrDecryptionOptions *decryption_options,
                                                uint8_t **result,
                                                size_t *result_length,
                                                char **error);

int32_t psr_bloom_filter_hash(const uint8_t *value,
                              size_t value_length,
                              uint64_t *hash,
                              char **error);

int32_t psr_bloom_filter_find_hash(const uint8_t *bitset,
                                   size_t bitset_length,
                                   uint64_t hash,
                                   uint8_t *found,
                                   char **error);

int32_t psr_bloom_filter_check(const uint8_t *bitset,
                               size_t bitset_length,
                               const uint8_t *value,
                               size_t value_length,
                               uint8_t *found,
                               char **error);

void psr_reader_buffer_free(uint8_t *data, size_t data_length);

#ifdef __cplusplus
}  // extern "C"
#endif  // __cplusplus

#endif  /* PARQUET_SHARP_RUST_FFI_H */
