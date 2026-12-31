using System;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Arterra.Core.Storage {
    internal sealed class RegionMapStorage : IDisposable {
        private const int MaxPages = 16;
        private static readonly GlobalKeyword PagedKeyword = GlobalKeyword.Create("REGION_MAP_PAGED");
        private static readonly int SlotsPerPageId = Shader.PropertyToID("_RegionMapSlotsPerPage");
        private static readonly int SlotWordsId = Shader.PropertyToID("_RegionMapSlotWords");
        private static readonly int WritePageId = Shader.PropertyToID("_RegionMapWritePage");
        private static readonly int[] PageIds = new int[MaxPages];

        private readonly ComputeBuffer[] pages;
        private readonly int slotsPerPage;
        private readonly int slotWords;

        static RegionMapStorage() {
            for (int page = 0; page < MaxPages; page++)
                PageIds[page] = Shader.PropertyToID("_RegionMapPage" + page);
        }

        internal int PageCount => pages.Length;
        internal int SlotCount { get; }
        internal ComputeBuffer DirectAddresses { get; private set; }
        internal bool IsPaged => PageCount > 1;

        internal RegionMapStorage(GraphicsResourceContext context, int slotCount, int slotWords, long maxBufferBytes) {
            if (slotCount <= 0) throw new ArgumentOutOfRangeException(nameof(slotCount));
            if (slotWords <= 0) throw new ArgumentOutOfRangeException(nameof(slotWords));
            SlotCount = slotCount;
            this.slotWords = slotWords;
            long maxWords = Math.Min(int.MaxValue, maxBufferBytes / sizeof(uint));
            slotsPerPage = (int)Math.Min(slotCount, (maxWords - 1) / slotWords);
            if (slotsPerPage <= 0)
                throw new InvalidOperationException("This device cannot fit one region map slot in a graphics buffer.");

            int pageCount = (slotCount - 1) / slotsPerPage + 1;
            if (pageCount > MaxPages)
                throw new InvalidOperationException("This region map requires more than 16 buffers on this device.");
            if ((slotCount + 1L) * sizeof(uint) * 2 > maxBufferBytes)
                throw new InvalidOperationException("The region map address table exceeds this device's graphics buffer limit.");

            pages = new ComputeBuffer[pageCount];
            try {
                for (int page = 0, remaining = slotCount; page < pageCount; page++) {
                    int count = Math.Min(slotsPerPage, remaining);
                    pages[page] = new ComputeBuffer(1 + count * slotWords, sizeof(uint), ComputeBufferType.Structured) {
                        name = IsPaged ? $"Region map cache {page + 1}" : "Region map cache"
                    };
                    remaining -= count;
                }

                var addresses = new uint2[checked(SlotCount + 1)];
                for (int slot = 1; slot <= SlotCount; slot++) {
                    // x is the offset in the backing buffer. y is the address stored in the lookup.
                    uint offset = (uint)OffsetOf(slot);
                    addresses[slot] = new uint2(offset, IsPaged ? (uint)slot : offset);
                }
                DirectAddresses = new ComputeBuffer(addresses.Length, sizeof(uint) * 2, ComputeBufferType.Structured) {
                    name = "Region map slot addresses"
                };
                context.SetBufferData(DirectAddresses, addresses);
            } catch {
                Dispose();
                throw;
            }
        }

        internal int PageOf(int slot) => (slot - 1) / slotsPerPage;

        internal ComputeBuffer GetBuffer(int slot, out int offset) {
            offset = OffsetOf(slot);
            return pages[PageOf(slot)];
        }

        internal void BindGlobalReads(int singleBufferId) {
            Shader.SetKeyword(PagedKeyword, IsPaged);
            if (!IsPaged) {
                Shader.SetGlobalBuffer(singleBufferId, pages[0]);
                return;
            }

            Shader.SetGlobalInteger(SlotsPerPageId, slotsPerPage);
            Shader.SetGlobalInteger(SlotWordsId, slotWords);
            for (int page = 0; page < MaxPages; page++)
                Shader.SetGlobalBuffer(PageIds[page], ReadPage(page));
        }

        internal void ClearGlobalReads(int singleBufferId) {
            Shader.SetKeyword(PagedKeyword, false);
            if (!IsPaged) {
                Shader.SetGlobalBuffer(singleBufferId, (ComputeBuffer)null);
                return;
            }

            for (int page = 0; page < MaxPages; page++)
                Shader.SetGlobalBuffer(PageIds[page], (ComputeBuffer)null);
        }

        internal void BindReads(Material material, int singleBufferId) {
            if (!IsPaged) {
                material.SetBuffer(singleBufferId, pages[0]);
                return;
            }

            for (int page = 0; page < MaxPages; page++)
                material.SetBuffer(PageIds[page], ReadPage(page));
        }

        internal void BindReads(GraphicsResourceContext context, ComputeShader shader, int kernel, int singleBufferId) {
            if (!IsPaged) {
                context.SetBuffer(shader, kernel, singleBufferId, pages[0]);
                return;
            }

            BindPageReads(context, shader, kernel);
        }

        internal void BindWritePage(GraphicsResourceContext context, ComputeShader shader, int kernel, int bufferId, int page) {
            context.SetBuffer(shader, kernel, bufferId, pages[page]);
            if (!IsPaged) return;

            context.SetInt(shader, WritePageId, page);
            BindPageReads(context, shader, kernel, page);
        }

        private int OffsetOf(int slot) => 1 + ((slot - 1) % slotsPerPage) * slotWords;

        private void BindPageReads(GraphicsResourceContext context, ComputeShader shader, int kernel, int writePage = -1) {
            for (int page = 0; page < MaxPages; page++)
                context.SetBuffer(shader, kernel, PageIds[page], ReadPage(page, writePage));
        }

        private ComputeBuffer ReadPage(int page, int writePage = -1) {
            if (page < PageCount && page != writePage) return pages[page];
            // All read bindings need a buffer. The writable page is read through its UAV.
            return pages[writePage == 0 ? 1 : 0];
        }

        public void Dispose() {
            DirectAddresses?.Release();
            DirectAddresses = null;
            for (int page = 0; page < pages.Length; page++) {
                pages[page]?.Release();
                pages[page] = null;
            }
        }
    }
}
