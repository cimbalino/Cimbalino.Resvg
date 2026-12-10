use std::sync::{Arc, Mutex, MutexGuard};

use resvg::usvg::{self, fontdb};

use crate::error::Error;

/// A set of fonts available to text in documents.
///
/// Fonts can be added until the database is first used to parse a document. At that
/// point it is frozen into a resolver that is shared by every later parse. When system
/// fonts are requested, the (comparatively slow) system font scan is deferred until a
/// document actually contains text.
pub struct FontDatabase {
    state: Mutex<State>,
}

enum State {
    Building {
        db: fontdb::Database,
        load_system_fonts: bool,
    },
    Frozen(Arc<usvg::FontdbResolver>),
    /// Only reachable if freezing panicked.
    Poisoned,
}

impl FontDatabase {
    pub fn new(load_system_fonts: bool) -> Self {
        Self {
            state: Mutex::new(State::Building {
                db: fontdb::Database::new(),
                load_system_fonts,
            }),
        }
    }

    fn lock(&self) -> MutexGuard<'_, State> {
        // A panic while holding the lock leaves the state consistent enough to keep going.
        self.state.lock().unwrap_or_else(|e| e.into_inner())
    }

    fn with_builder(
        &self,
        f: impl FnOnce(&mut fontdb::Database) -> Result<(), Error>,
    ) -> Result<(), Error> {
        match &mut *self.lock() {
            State::Building { db, .. } => f(db),
            _ => Err(Error::InvalidState(
                "fonts cannot be added after the font database has been used to load a document"
                    .to_owned(),
            )),
        }
    }

    pub fn load_font_data(&self, data: Vec<u8>) -> Result<(), Error> {
        self.with_builder(|db| {
            let before = db.len();
            db.load_font_data(data);
            if db.len() == before {
                return Err(Error::InvalidArgument(
                    "the data does not contain a supported font".to_owned(),
                ));
            }
            Ok(())
        })
    }

    pub fn load_font_file(&self, path: &str) -> Result<(), Error> {
        self.with_builder(|db| {
            let before = db.len();
            db.load_font_file(path)
                .map_err(|e| Error::Io(format!("cannot read font file '{path}': {e}")))?;
            if db.len() == before {
                return Err(Error::InvalidArgument(format!(
                    "'{path}' does not contain a supported font"
                )));
            }
            Ok(())
        })
    }

    /// Freezes the database (on first call) and returns the shared resolver.
    pub fn resolver(&self) -> Arc<usvg::FontdbResolver> {
        let mut state = self.lock();
        if let State::Frozen(resolver) = &*state {
            return resolver.clone();
        }
        let State::Building {
            db,
            load_system_fonts,
        } = std::mem::replace(&mut *state, State::Poisoned)
        else {
            panic!("font database is unusable after an earlier failure");
        };
        let resolver = Arc::new(usvg::FontdbResolver::new(move || {
            let mut db = db;
            if load_system_fonts {
                db.load_system_fonts();
            }
            db
        }));
        *state = State::Frozen(resolver.clone());
        resolver
    }
}
