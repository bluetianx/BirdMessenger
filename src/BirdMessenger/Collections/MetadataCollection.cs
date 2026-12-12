using BirdMessenger.Infrastructure;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace BirdMessenger.Collections
{
    /// <summary>Stores plain-text upload metadata and serializes it for the Upload-Metadata header.</summary>
    public class MetadataCollection : IDictionary<string, string>
    {
        private Dictionary<string, string> _container;

        /// <summary>Creates an empty metadata collection with case-sensitive keys.</summary>
        public MetadataCollection()
        {
            _container = new Dictionary<string, string>();
        }

        private void validateMetadata(string key)
        {
            if (key.Contains(" "))
            {
                throw new TusException("Metadata key must not contain spaces.");
            }
            if (key.Contains(","))
            {
                throw new TusException("Metadata key must not contain commas.");
            }
        }

        /// <summary>Gets or sets the plain-text value for a key.</summary>
        /// <param name="key">The metadata key. Spaces and commas are invalid.</param>
        /// <exception cref="TusException">The key contains a space or comma.</exception>
        /// <exception cref="KeyNotFoundException">The requested key is missing when reading the value.</exception>
        public string this[string key]
        {
            get => _container[key];
            set
            {
                validateMetadata(key);
                _container[key] = value;
            }
        }

        /// <summary>The metadata keys in the collection.</summary>
        public ICollection<string> Keys => _container.Keys;

        /// <summary>The original text values before encoding.</summary>
        public ICollection<string> Values => _container.Values;

        /// <summary>The number of metadata entries.</summary>
        public int Count => _container.Count;

        /// <summary>Always false because entries can be added and removed.</summary>
        public bool IsReadOnly => false;

        /// <summary>Adds a key and its unencoded value.</summary>
        /// <param name="key">The metadata key. Spaces and commas are invalid.</param>
        /// <param name="value">The text to encode when serializing metadata.</param>
        /// <exception cref="TusException">The key contains a space or comma.</exception>
        /// <exception cref="ArgumentException">The key already exists.</exception>
        public void Add(string key, string value)
        {
            validateMetadata(key);
            _container.Add(key, value);
        }

        /// <summary>Adds an entry to the upload metadata.</summary>
        /// <param name="item">A key and its plain-text value.</param>
        /// <exception cref="TusException">The key contains a space or comma.</exception>
        /// <exception cref="ArgumentException">The key already exists.</exception>
        public void Add(KeyValuePair<string, string> item)
        {
            Add(item.Key, item.Value);
        }

        /// <summary>Adds the file name under the <c>fileName</c> key.</summary>
        /// <param name="fileName">The original file name to send to the server.</param>
        /// <exception cref="ArgumentException">A file name has already been added.</exception>
        public void AddFileName(string fileName)
        {
            Add(FileNameMetadataName,fileName);
        }

        /// <summary>Removes every metadata entry.</summary>
        public void Clear()
        {
            _container.Clear();
        }

        /// <summary>Checks for a matching metadata entry.</summary>
        /// <param name="item">The key and value to find.</param>
        /// <returns>True if both the key and its value match.</returns>
        public bool Contains(KeyValuePair<string, string> item)
        {
            return _container.Contains(item);
        }

        /// <summary>Checks whether a metadata key exists.</summary>
        /// <param name="key">The key to find.</param>
        /// <returns>True if the key is present.</returns>
        public bool ContainsKey(string key)
        {
            return _container.ContainsKey(key);
        }

        /// <summary>Copies entries into an array.</summary>
        /// <param name="array">The destination array.</param>
        /// <param name="arrayIndex">The zero-based starting index in the destination.</param>
        public void CopyTo(KeyValuePair<string, string>[] array, int arrayIndex)
        {
            (_container as IDictionary<string, string>).CopyTo(array, arrayIndex);
        }

        /// <summary>Enumerates the metadata entries.</summary>
        /// <returns>An enumerator over the keys and their unencoded values.</returns>
        public IEnumerator<KeyValuePair<string, string>> GetEnumerator()
        {
            return _container.GetEnumerator();
        }

        /// <summary>Removes the entry for a key.</summary>
        /// <param name="key">The metadata key to remove.</param>
        /// <returns>True if an entry was removed.</returns>
        public bool Remove(string key)
        {
            return _container.Remove(key);
        }

        /// <summary>Removes the entry identified by the supplied key.</summary>
        /// <param name="item">The entry whose key to remove. The value is ignored.</param>
        /// <returns>True if the key existed.</returns>
        public bool Remove(KeyValuePair<string, string> item)
        {
            return _container.Remove(item.Key);
        }

        /// <summary>Looks up a metadata value.</summary>
        /// <param name="key">The key to find.</param>
        /// <param name="value">Receives the plain-text value, or null if the key is absent.</param>
        /// <returns>True if the key exists.</returns>
        public bool TryGetValue(string key, out string value)
        {
            return _container.TryGetValue(key, out value);
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return ((IEnumerable)_container).GetEnumerator();
        }

        /// <summary>Encodes values as UTF-8 and Base64 for the Upload-Metadata header.</summary>
        /// <returns>Comma-separated key and encoded value pairs, or an empty string if there are no entries.</returns>
        public string Serialize()
        {
            string[] meta = new string[this.Count];
            int index = 0;
            foreach (var item in this)
            {
                string key = item.Key;
                string value = Convert.ToBase64String(Encoding.UTF8.GetBytes(item.Value));
                meta[index++] = $"{key} {value}";
            }

            return string.Join(",", meta);
        }

        /// <summary>The metadata key <c>fileName</c> used by <see cref="AddFileName"/>.</summary>
        public static readonly string FileNameMetadataName = "fileName";
    }
}
