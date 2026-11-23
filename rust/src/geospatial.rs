use std::collections::BTreeSet;
use std::sync::{Arc, Once};

use parquet::basic::LogicalType;
use parquet::geospatial::accumulator::{
    GeoStatsAccumulator, GeoStatsAccumulatorFactory, init_geo_stats_accumulator_factory,
};
use parquet::geospatial::bounding_box::BoundingBox;
use parquet::geospatial::statistics::GeospatialStatistics;
use parquet::schema::types::ColumnDescPtr;

static INIT_GEO_ACCUMULATOR: Once = Once::new();

pub(crate) fn ensure_geo_stats_accumulator_initialized() {
    INIT_GEO_ACCUMULATOR.call_once(|| {
        let _ = init_geo_stats_accumulator_factory(Arc::new(WkbGeoStatsAccumulatorFactory));
    });
}

#[derive(Debug, Default)]
struct WkbGeoStatsAccumulatorFactory;

impl GeoStatsAccumulatorFactory for WkbGeoStatsAccumulatorFactory {
    fn new_accumulator(&self, descr: &ColumnDescPtr) -> Box<dyn GeoStatsAccumulator> {
        match descr.logical_type_ref() {
            Some(LogicalType::Geometry { .. }) => Box::new(WkbGeometryStatsAccumulator::default()),
            _ => Box::new(VoidGeoStatsAccumulator),
        }
    }
}

#[derive(Debug)]
struct VoidGeoStatsAccumulator;

impl GeoStatsAccumulator for VoidGeoStatsAccumulator {
    fn is_valid(&self) -> bool {
        false
    }

    fn update_wkb(&mut self, _wkb: &[u8]) {}

    fn finish(&mut self) -> Option<Box<GeospatialStatistics>> {
        None
    }
}

#[derive(Debug, Clone, Copy)]
struct Interval {
    lo: f64,
    hi: f64,
}

impl Default for Interval {
    fn default() -> Self {
        Self {
            lo: f64::INFINITY,
            hi: f64::NEG_INFINITY,
        }
    }
}

impl Interval {
    fn is_empty(self) -> bool {
        self.lo > self.hi
    }

    fn add(&mut self, value: f64) {
        if !value.is_nan() {
            self.lo = self.lo.min(value);
            self.hi = self.hi.max(value);
        }
    }

    fn merge(&mut self, other: Self) {
        if !other.is_empty() {
            self.lo = self.lo.min(other.lo);
            self.hi = self.hi.max(other.hi);
        }
    }
}

#[derive(Debug, Default, Clone, Copy)]
struct Bounds {
    x: Interval,
    y: Interval,
    z: Interval,
    m: Interval,
}

impl Bounds {
    fn merge(&mut self, other: Self) {
        self.x.merge(other.x);
        self.y.merge(other.y);
        self.z.merge(other.z);
        self.m.merge(other.m);
    }
}

#[derive(Debug, Default)]
struct WkbGeometryStatsAccumulator {
    bounds: Bounds,
    geometry_types: BTreeSet<i32>,
    invalid: bool,
}

impl GeoStatsAccumulator for WkbGeometryStatsAccumulator {
    fn is_valid(&self) -> bool {
        !self.invalid
    }

    fn update_wkb(&mut self, wkb: &[u8]) {
        if self.invalid {
            return;
        }
        let mut cursor = WkbCursor::new(wkb);
        let mut item_bounds = Bounds::default();
        match cursor.read_geometry(&mut item_bounds, 0) {
            Ok(code) if cursor.is_eof() => {
                self.bounds.merge(item_bounds);
                self.geometry_types.insert(code as i32);
            }
            _ => {
                self.invalid = true;
            }
        }
    }

    fn finish(&mut self) -> Option<Box<GeospatialStatistics>> {
        if self.invalid {
            self.bounds = Bounds::default();
            self.geometry_types.clear();
            self.invalid = false;
            return None;
        }

        let bbox = if self.bounds.x.is_empty() || self.bounds.y.is_empty() {
            None
        } else {
            let mut bb = BoundingBox::new(
                self.bounds.x.lo,
                self.bounds.x.hi,
                self.bounds.y.lo,
                self.bounds.y.hi,
            );
            if !self.bounds.z.is_empty() {
                bb = bb.with_zrange(self.bounds.z.lo, self.bounds.z.hi);
            }
            if !self.bounds.m.is_empty() {
                bb = bb.with_mrange(self.bounds.m.lo, self.bounds.m.hi);
            }
            Some(bb)
        };

        let geospatial_types = if self.geometry_types.is_empty() {
            None
        } else {
            Some(self.geometry_types.iter().copied().collect())
        };

        self.bounds = Bounds::default();
        self.geometry_types.clear();

        Some(Box::new(GeospatialStatistics::new(bbox, geospatial_types)))
    }
}

#[derive(Clone, Copy)]
enum Endian {
    Big,
    Little,
}

struct WkbCursor<'a> {
    bytes: &'a [u8],
    offset: usize,
}

const MAX_WKB_NESTING_DEPTH: usize = 32;

impl<'a> WkbCursor<'a> {
    fn new(bytes: &'a [u8]) -> Self {
        Self { bytes, offset: 0 }
    }

    fn is_eof(&self) -> bool {
        self.offset == self.bytes.len()
    }

    fn read_u8(&mut self) -> Result<u8, ()> {
        let byte = *self.bytes.get(self.offset).ok_or(())?;
        self.offset += 1;
        Ok(byte)
    }

    fn read_u32(&mut self, endian: Endian) -> Result<u32, ()> {
        let slice = self.bytes.get(self.offset..self.offset + 4).ok_or(())?;
        self.offset += 4;
        let arr: [u8; 4] = slice.try_into().map_err(|_| ())?;
        Ok(match endian {
            Endian::Big => u32::from_be_bytes(arr),
            Endian::Little => u32::from_le_bytes(arr),
        })
    }

    fn read_f64(&mut self, endian: Endian) -> Result<f64, ()> {
        let slice = self.bytes.get(self.offset..self.offset + 8).ok_or(())?;
        self.offset += 8;
        let arr: [u8; 8] = slice.try_into().map_err(|_| ())?;
        let value = match endian {
            Endian::Big => f64::from_be_bytes(arr),
            Endian::Little => f64::from_le_bytes(arr),
        };
        if value.is_infinite() {
            return Err(());
        }
        Ok(value)
    }

    fn read_coord(
        &mut self,
        endian: Endian,
        dim_group: u32,
        bounds: &mut Bounds,
    ) -> Result<(), ()> {
        let x = self.read_f64(endian)?;
        let y = self.read_f64(endian)?;
        bounds.x.add(x);
        bounds.y.add(y);
        match dim_group {
            0 => {}
            1 => {
                let z = self.read_f64(endian)?;
                bounds.z.add(z);
            }
            2 => {
                let m = self.read_f64(endian)?;
                bounds.m.add(m);
            }
            3 => {
                let z = self.read_f64(endian)?;
                let m = self.read_f64(endian)?;
                bounds.z.add(z);
                bounds.m.add(m);
            }
            _ => return Err(()),
        }
        Ok(())
    }

    fn read_geometry(&mut self, bounds: &mut Bounds, depth: usize) -> Result<u32, ()> {
        if depth > MAX_WKB_NESTING_DEPTH {
            return Err(());
        }
        let endian = match self.read_u8()? {
            0 => Endian::Big,
            1 => Endian::Little,
            _ => return Err(()),
        };
        let code = self.read_u32(endian)?;
        let dim_group = code / 1000;
        let geom_type = code % 1000;
        if dim_group > 3 || !(1..=7).contains(&geom_type) {
            return Err(());
        }

        match geom_type {
            1 => {
                // Point
                self.read_coord(endian, dim_group, bounds)?;
            }
            2 => {
                // LineString
                let num_points = self.read_u32(endian)?;
                for _ in 0..num_points {
                    self.read_coord(endian, dim_group, bounds)?;
                }
            }
            3 => {
                // Polygon
                let num_rings = self.read_u32(endian)?;
                for _ in 0..num_rings {
                    let num_points = self.read_u32(endian)?;
                    for _ in 0..num_points {
                        self.read_coord(endian, dim_group, bounds)?;
                    }
                }
            }
            4 => {
                // MultiPoint
                let num_geoms = self.read_u32(endian)?;
                for _ in 0..num_geoms {
                    let child_code = self.read_geometry(bounds, depth + 1)?;
                    if child_code % 1000 != 1 {
                        return Err(());
                    }
                }
            }
            5 => {
                // MultiLineString
                let num_geoms = self.read_u32(endian)?;
                for _ in 0..num_geoms {
                    let child_code = self.read_geometry(bounds, depth + 1)?;
                    if child_code % 1000 != 2 {
                        return Err(());
                    }
                }
            }
            6 => {
                // MultiPolygon
                let num_geoms = self.read_u32(endian)?;
                for _ in 0..num_geoms {
                    let child_code = self.read_geometry(bounds, depth + 1)?;
                    if child_code % 1000 != 3 {
                        return Err(());
                    }
                }
            }
            7 => {
                // GeometryCollection
                let num_geoms = self.read_u32(endian)?;
                for _ in 0..num_geoms {
                    self.read_geometry(bounds, depth + 1)?;
                }
            }
            _ => return Err(()),
        }

        Ok(code)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn make_wkb_point_xy(x: f64, y: f64) -> Vec<u8> {
        let mut buf = Vec::with_capacity(21);
        buf.push(1); // little endian
        buf.extend_from_slice(&1u32.to_le_bytes()); // Point (1)
        buf.extend_from_slice(&x.to_le_bytes());
        buf.extend_from_slice(&y.to_le_bytes());
        buf
    }

    fn make_wkb_point_xyz(x: f64, y: f64, z: f64) -> Vec<u8> {
        let mut buf = Vec::with_capacity(29);
        buf.push(1); // little endian
        buf.extend_from_slice(&1001u32.to_le_bytes()); // Point Z (1001)
        buf.extend_from_slice(&x.to_le_bytes());
        buf.extend_from_slice(&y.to_le_bytes());
        buf.extend_from_slice(&z.to_le_bytes());
        buf
    }

    fn make_wkb_point_xyzm(x: f64, y: f64, z: f64, m: f64) -> Vec<u8> {
        let mut buf = Vec::with_capacity(37);
        buf.push(1); // little endian
        buf.extend_from_slice(&3001u32.to_le_bytes()); // Point ZM (3001)
        buf.extend_from_slice(&x.to_le_bytes());
        buf.extend_from_slice(&y.to_le_bytes());
        buf.extend_from_slice(&z.to_le_bytes());
        buf.extend_from_slice(&m.to_le_bytes());
        buf
    }

    #[test]
    fn accumulator_computes_2d_3d_4d_bounds_and_types() {
        let mut acc = WkbGeometryStatsAccumulator::default();
        assert!(acc.is_valid());

        acc.update_wkb(&make_wkb_point_xy(10.0, 20.0));
        acc.update_wkb(&make_wkb_point_xyz(-5.0, 42.5, 100.0));
        acc.update_wkb(&make_wkb_point_xyzm(3.0, -8.0, -25.0, 7.5));

        let stats = acc.finish().expect("expected geo statistics");
        assert_eq!(stats.geospatial_types(), Some(&vec![1, 1001, 3001]));
        let bbox = stats.bounding_box().expect("expected bounding box");
        assert_eq!(bbox.get_xmin(), -5.0);
        assert_eq!(bbox.get_xmax(), 10.0);
        assert_eq!(bbox.get_ymin(), -8.0);
        assert_eq!(bbox.get_ymax(), 42.5);
        assert_eq!(bbox.get_zmin(), Some(-25.0));
        assert_eq!(bbox.get_zmax(), Some(100.0));
        assert_eq!(bbox.get_mmin(), Some(7.5));
        assert_eq!(bbox.get_mmax(), Some(7.5));
    }

    #[test]
    fn accumulator_ignores_nan_coordinates_and_rejects_invalid_wkb() {
        let mut acc = WkbGeometryStatsAccumulator::default();
        acc.update_wkb(&make_wkb_point_xy(f64::NAN, f64::NAN));
        let stats = acc
            .finish()
            .expect("expected geo statistics for empty point");
        assert!(stats.bounding_box().is_none());
        assert_eq!(stats.geospatial_types(), Some(&vec![1]));

        acc.update_wkb(&[1, 2, 3]);
        assert!(!acc.is_valid());
        assert!(acc.finish().is_none());
    }
}
